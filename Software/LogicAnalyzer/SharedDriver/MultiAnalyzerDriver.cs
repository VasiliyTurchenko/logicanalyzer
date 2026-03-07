using System.Diagnostics;

namespace SharedDriver;

public class MultiAnalyzerDriver : AnalyzerDriverBase
{
    /*

    VID/PID: 1902/3020
    Windows: HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\usbser\Enum
             HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\USB\VID_1209&PID_3020&MI_00

    Linux:   /sys/bus/usb/devices/x-y
             /sys/bus/usb/devices/x-y:1-0/tty
     */

    #region Properties

    public override bool    IsCapturing   => capturing;
    public override bool    IsNetwork     => false;
    public override string? DeviceVersion { get; }

    public override int ChannelCount {
        get { return connectedDevices.Min(d => d.ChannelCount) * connectedDevices.Length; }
    }

    public override int MaxFrequency {
        get { return connectedDevices.Min(d => d.MaxFrequency); }
    }

    public override int MinFrequency {
        get { return connectedDevices.Max(d => d.MinFrequency); }
    }

    public override int BufferSize {
        get { return connectedDevices.Min(d => d.BufferSize); }
    }

    public override List<List<uint>> Voltages {
        get {
            List<List<uint>> retVal = [];
            retVal.AddRange(connectedDevices.Select(dev => dev.Voltages[0]));
            return retVal;
        }
        set {
            var temp = value;
            if (value.Count != connectedDevices.Length)
                throw new ArgumentException("Number of voltages groups must be equal to number of connected devices.");
            var i = 0;
            foreach (var dev in connectedDevices) {
                dev.Voltages.Clear();
                dev.Voltages.Add(temp[i]);
                i++;
            }
        }
    }

    public override List<bool> IsSetVoltSupported {
        get {
            List<bool> isSetVoltSupported = [];
            isSetVoltSupported.AddRange(connectedDevices.Select(dev => dev.IsSetVoltSupported[0]));
            return isSetVoltSupported;
        }
        set => throw new NotSupportedException("Set via constructor or specific methods only");
    }


    public override int BlastFrequency => 0;

    public override AnalyzerDriverType DriverType => AnalyzerDriverType.Multi;

    #endregion

    #region Events

    public override event EventHandler<CaptureEventArgs>? CaptureCompleted;

    #endregion

    #region Variables

    //Multidevice variables
    private readonly LogicAnalyzerDriver[] connectedDevices;
    private          DeviceCapture[]?      tempCapture;
    private          CaptureSession?       sourceSession;

    private readonly object locker = new();

    //General data
    private          bool    capturing = false;

    //Optional callback
    private Action<CaptureEventArgs>? currentCaptureHandler;

    #endregion

    public MultiAnalyzerDriver(string[] ConnectionStrings) //First connection string must belong to the master device
    {
        if (ConnectionStrings == null || ConnectionStrings.Length < 2 || ConnectionStrings.Length > 5)
            throw new ArgumentOutOfRangeException(nameof(ConnectionStrings),
                                                  $"Invalid devices specified, 2 to 5 connection strings must be provided");

        var pos = 0;
        connectedDevices = new LogicAnalyzerDriver[ConnectionStrings.Length];

        try {
            for (pos = 0; pos < ConnectionStrings.Length; pos++)
                connectedDevices[pos] = new LogicAnalyzerDriver(ConnectionStrings[pos]);
            foreach (var dev in connectedDevices)
                dev.CaptureCompleted += Dev_CaptureCompleted;
        }
        catch (Exception ex) {
            foreach (var t in connectedDevices) t.Dispose();
            throw new DeviceConnectionException($"Error connecting to device {ConnectionStrings[pos]}.", ex);
        }

        DeviceVersion? masterVersion = null;

        foreach (var device in connectedDevices) {
            var devVer = VersionValidator.GetVersion(device.DeviceVersion);
            if (!devVer.IsValid) {
                Dispose();
                throw new
                    DeviceConnectionException($"Invalid device version ({device.DeviceVersion}) found on device {ConnectionStrings[(int)device.Tag]}");
            }

            if (masterVersion == null) {
                masterVersion = devVer;
            }
            else {
                if (masterVersion.Major == devVer.Major && masterVersion.Minor == devVer.Minor) continue;
                Dispose();
                throw new
                    DeviceConnectionException($"Different device versions found. Master version: V{masterVersion.Major}_{masterVersion.Minor}, device {ConnectionStrings[(int)device.Tag]} version: V{devVer.Major}_{devVer.Minor}.");
            }
        }

        if (masterVersion == null)
            throw new DeviceConnectionException("No devices found.");
        DeviceVersion = $"MULTI_ANALYZER_{masterVersion.Major}_{masterVersion.Minor}";
    }

    #region Voltage settings

    public override CaptureError SetVoltages(List<List<uint>> voltagesToSet)
    {
        try {
            if (voltagesToSet.Count != connectedDevices.Length) return CaptureError.BadParams;

            if (capturing) return CaptureError.Busy;

            var i = 0;
            foreach (var dev in connectedDevices) {
                var result = dev.SetVoltages([voltagesToSet[i]]);
                if (result != CaptureError.None) return result;
                i++;
                continue;
            }

            return CaptureError.None;
        }
        catch {
            return CaptureError.HardwareError;
        }
    }

    public override CaptureError SetVoltages()
    {
        foreach (var dev in connectedDevices) {
            var result = dev.SetVoltages();
            if (result != CaptureError.None) return result;
        }

        return CaptureError.None;
    }

    #endregion

    #region Capture code

    public override CaptureError StartCapture(CaptureSession            Session,
                                              Action<CaptureEventArgs>? CaptureCompletedHandler = null)
    {
        if (Session.TriggerType == TriggerType.Edge)
            return CaptureError.BadParams;

        try {
            if (capturing)
                return CaptureError.Busy;

            if (Session.CaptureChannels == null || Session.CaptureChannels.Length < 0)
                return CaptureError.BadParams;

            var numChan = Session.CaptureChannels.Select(c => c.ChannelNumber).ToArray();

            var captureLimits = GetLimits(numChan);
            var captureMode   = GetCaptureMode(numChan);

            if (
                numChan.Min() < 0 ||
                numChan.Max() > ChannelCount - 1 ||
                Session.TriggerBitCount < 1 ||
                Session.TriggerBitCount > 16 ||
                Session.TriggerChannel < 0 ||
                Session.TriggerChannel > 15 ||
                Session.TriggerChannel + Session.TriggerBitCount >
                (Session.TriggerType == TriggerType.Complex ? 16 : 5) ||
                Session.PreTriggerSamples < captureLimits.MinPreSamples ||
                Session.PostTriggerSamples < captureLimits.MinPostSamples ||
                Session.PreTriggerSamples > captureLimits.MaxPreSamples ||
                Session.PostTriggerSamples > captureLimits.MaxPostSamples ||
                Session.PreTriggerSamples + Session.PostTriggerSamples > captureLimits.MaxTotalSamples ||
                Session.Frequency < MinFrequency ||
                Session.Frequency > MaxFrequency ||
                Session.Voltages.Count != connectedDevices.Length
            )
                return CaptureError.BadParams;


            var channelsPerDevice = SplitChannelsPerDevice(numChan);

            if (channelsPerDevice.Length > numChan.Length || channelsPerDevice[0].Length < 1)
                return CaptureError.BadParams;

            var samplePeriod = 1000000000.0 / Session.Frequency;
            var delay = Session.TriggerType == TriggerType.Fast
                            ? TriggerDelays.FastTriggerDelay
                            : TriggerDelays.ComplexTriggerDelay;
            var offset = (int)Math.Round(delay / samplePeriod + 0.3, 0);

            tempCapture = new DeviceCapture[connectedDevices.Length];

            for (var bc = 0; bc < tempCapture.Length; bc++)
                tempCapture[bc] = new DeviceCapture();

            currentCaptureHandler = CaptureCompletedHandler;
            sourceSession         = Session;

            capturing = true;

            var channelsCapturing = 1;

            //Start capturing on all devices except master, master will be the last one to start
            for (var slaveDeviceIdx = 1; slaveDeviceIdx < channelsPerDevice.Length; slaveDeviceIdx++) {
                var slaveDevChannels = channelsPerDevice[slaveDeviceIdx];

                if (slaveDevChannels.Length == 0) {
                    tempCapture[slaveDeviceIdx].Completed = true;
                    continue;
                }

                var slaveDevSession = Session.CloneForDevice(slaveDeviceIdx);

                slaveDevSession.CaptureChannels = new AnalyzerChannel[slaveDevChannels.Length];

                for (var bChan = 0; bChan < slaveDevChannels.Length; bChan++)
                    slaveDevSession.CaptureChannels[bChan] =
                        new AnalyzerChannel { ChannelNumber = slaveDevChannels[bChan] };

                slaveDevSession.TriggerChannel     = 24;
                slaveDevSession.TriggerType        = TriggerType.Edge;
                slaveDevSession.PreTriggerSamples  = Session.PreTriggerSamples + offset;
                slaveDevSession.PostTriggerSamples = Session.PostTriggerSamples - offset;
                slaveDevSession.LoopCount          = 0;
                slaveDevSession.MeasureBursts      = false;
                slaveDevSession.TriggerInverted    = false;

                connectedDevices[slaveDeviceIdx].Tag = channelsCapturing;
                var err = connectedDevices[slaveDeviceIdx].StartCapture(slaveDevSession);

                if (err != CaptureError.None) {
                    StopCapture();
                    return err;
                }

                channelsCapturing++;
            }

            connectedDevices[0].Tag = 0;

            var chanMaster = channelsPerDevice[0];

            var masterSes = Session.CloneForDevice(0);
            masterSes.CaptureChannels = new AnalyzerChannel[chanMaster.Length];

            for (var bChan = 0; bChan < chanMaster.Length; bChan++)
                masterSes.CaptureChannels[bChan] = new AnalyzerChannel { ChannelNumber = chanMaster[bChan] };

            var errMaster = connectedDevices[0].StartCapture(masterSes);

            if (errMaster == CaptureError.None) return CaptureError.None;
            StopCapture();
            return errMaster;
        }
        catch {
            return CaptureError.UnexpectedError;
        }
    }

    public override bool StopCapture()
    {
        if (!capturing)
            return false;

        foreach (var dev in connectedDevices)
            dev.StopCapture();

        capturing = false;

        return true;
    }

    private void Dev_CaptureCompleted(object? sender, CaptureEventArgs e)
    {
        lock (locker) {
            if (!capturing)
                return;

            if (!e.Success) {
                StopCapture();

                tempCapture = null;

                if (currentCaptureHandler != null)
                    currentCaptureHandler(new CaptureEventArgs { Success = false, Session = sourceSession });
                else
                    CaptureCompleted?.Invoke(this, new CaptureEventArgs { Success = false, Session = sourceSession });

                return;
            }

            var idx = (int)((sender as LogicAnalyzerDriver)?.Tag ?? throw new InvalidOperationException());

            Debug.Assert(tempCapture != null, nameof(tempCapture) + " != null");
            tempCapture[idx].Session   = e.Session;
            tempCapture[idx].Completed = true;

            if (!tempCapture.All(c => c.Completed)) return;
            {
                var maxChanPerDev = connectedDevices.Min(c => c.ChannelCount);

                for (var buc = 0; buc < tempCapture.Length; buc++)
                    if (tempCapture[buc].Session != null)
                        foreach (var chan in tempCapture[buc].Session.CaptureChannels) {
                            var destChan =
                                sourceSession.CaptureChannels.First(c => c.ChannelNumber ==
                                                                         chan.ChannelNumber + buc * maxChanPerDev);

                            destChan.Samples = chan.Samples;
                        }

                if (currentCaptureHandler != null)
                    currentCaptureHandler(new CaptureEventArgs { Success = true, Session = sourceSession });
                else if (CaptureCompleted != null)
                    CaptureCompleted(this, new CaptureEventArgs { Success = true, Session = sourceSession });

                capturing = false;
            }
        }
    }

    #endregion

    #region Bootloader-related functions

    public override bool EnterBootloader()
    {
        try {
            return !capturing && connectedDevices.All(d => d.EnterBootloader());
        }
        catch {
            return false;
        }
    }

    #endregion

    #region Device information functions

    protected override CaptureMode GetCaptureMode(int[] Channels)
    {
        var split      = SplitChannelsPerDevice(Channels);
        var maxChannel = split.Select(c => c.DefaultIfEmpty(0).Max()).DefaultIfEmpty(0).Max();
        return maxChannel < 8 ? CaptureMode.Channels_8 :
               maxChannel < 16 ? CaptureMode.Channels_16 : CaptureMode.Channels_24;
    }

    /**
     * Splits all channel to groups by number of connected devices
     */
    private int[][] SplitChannelsPerDevice(int[] Channels)
    {
        var channelsPerDevice = new List<int[]>();

        var maxChanPerDev = connectedDevices.Min(c => c.ChannelCount);

        for (var connDevId = 0; connDevId < connectedDevices.Length; connDevId++) {
            var firstChan = connDevId * maxChanPerDev;
            var lastChan  = (connDevId + 1) * maxChanPerDev;

            var devChan = Channels.Where(c => c >= firstChan && c < lastChan).Select(c => c - firstChan).ToArray();
            channelsPerDevice.Add(devChan);
        }

        return channelsPerDevice.ToArray();
    }

    public override CaptureLimits GetLimits(int[] Channels)
    {
        var split  = SplitChannelsPerDevice(Channels);
        var limits = connectedDevices.Select((dev, idx) => dev.GetLimits(split[idx])).ToArray();

        var minimalLimits = new CaptureLimits {
                                                  MinPreSamples  = limits.Max(l => l.MinPreSamples),
                                                  MaxPreSamples  = limits.Min(l => l.MaxPreSamples),
                                                  MinPostSamples = limits.Max(l => l.MinPostSamples),
                                                  MaxPostSamples = limits.Min(l => l.MaxPostSamples)
                                              };

        return minimalLimits;
    }

    #endregion

    #region Network-related functions

    public override unsafe bool SendNetworkConfig(string AccesPointName, string Password, string ipAddress, ushort Port)
    {
        return false;
    }

    public override string? GetVoltageStatus()
    {
        return "UNSUPPORTED";
    }

    #endregion

    #region IDisposable implementation

    public override void Dispose()
    {
        foreach (var dev in connectedDevices)
            dev.Dispose();
    }

    #endregion

    private class DeviceCapture
    {
        public bool            Completed { get; set; }
        public CaptureSession? Session   { get; set; }
    }
}