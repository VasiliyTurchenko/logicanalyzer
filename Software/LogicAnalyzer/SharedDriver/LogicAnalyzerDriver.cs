using System.Data.SqlTypes;
using System.Diagnostics;
using System.IO.Ports;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using SharedDriver.Helpers;

namespace SharedDriver;

public class LogicAnalyzerDriver : AnalyzerDriverBase
{
    #region Constants and static vars

    private static readonly Regex regAddressPort = new(@"([0-9]+\.[0-9]+\.[0-9]+\.[0-9]+)\:([0-9]+)");
    private static readonly Regex regChan        = new("^CHANNELS:([0-9]+)$");
    private static readonly Regex regBuf         = new("^BUFFER:([0-9]+)$");
    private static readonly Regex regFreq        = new("^FREQ:([0-9]+)$");
    private static readonly Regex regBlast       = new("^BLASTFREQ:([0-9]+)$");

    #endregion

    #region Properties

    public override bool    IsCapturing    => capturing;
    public override bool    IsNetwork      => isNetwork;
    public override string? DeviceVersion  => version;
    public override int     ChannelCount   => channelCount;
    public override int     MaxFrequency   => maxFrequency;
    public override int     BlastFrequency => blastFrequency;
    public override int     BufferSize     => bufferSize;

    private bool isSetVoltSupported = false;

    public override List<bool> IsSetVoltSupported {
        get => [isSetVoltSupported];
        set => throw new NotSupportedException("Set via constructor or specific methods only");
    }

    private List<uint> voltages = [];

    public override List<List<uint>> Voltages {
        get => [voltages];
        set {
            if (value.Count != 1) throw new ArgumentException("Number of devices must be equal to 1.");
            if (value[0].Count != 4) throw new ArgumentException("Number of input groups must be equal to 4.");
            voltages = value[0];
            Console.WriteLine(string.Join(", ", voltages));
        }
    }

    public override AnalyzerDriverType DriverType =>
        isNetwork ? AnalyzerDriverType.Network : AnalyzerDriverType.Serial;

    #endregion

    #region Events

    public override event EventHandler<CaptureEventArgs>? CaptureCompleted;

    #endregion

    #region Variables

    //General data
    private bool    capturing = false;
    private bool    isNetwork;
    private string? version;
    private int     channelCount;
    private int     maxFrequency;
    private int     blastFrequency;
    private int     bufferSize;
    private string? devAddr;
    private ushort  devPort;

    //Comms variables
    private DebugStreamReader? readResponse;
    private BinaryReader?      readData;
    private Stream?            baseStream;
    private SerialPort?        sp;
    private TcpClient?         tcpClient;

    #endregion

    public LogicAnalyzerDriver(string ConnectionString)
    {
        if (ConnectionString is null)
            throw new ArgumentNullException(ConnectionString);

        if (ConnectionString.Contains(':'))
            InitNetwork(ConnectionString);
        else
            InitSerialPort(ConnectionString, 115200);
    }

    #region Initialization code

    private void ParseResponse()
    {
        Debug.Assert(readResponse != null, nameof(readResponse) + " != null");
        version = readResponse.ReadLine();
        var devVersion = VersionValidator.GetVersion(version);
        if (!devVersion.IsValid) {
            Dispose();
            throw new
                DeviceConnectionException($"Invalid device version {DeviceVersion}, minimum supported version: V{VersionValidator.MAJOR_VERSION}_{VersionValidator.MINOR_VERSION}");
        }

        var freq = readResponse.ReadLine();
        if (!GetFrequency(freq)) {
            Dispose();
            throw new DeviceConnectionException("Invalid device frequency response.");
        }

        var blast = readResponse.ReadLine();
        if (!GetBlastFrequency(blast)) {
            Dispose();
            throw new DeviceConnectionException("Invalid blast frequency response.");
        }

        var bufString = readResponse.ReadLine();
        if (!GetBufferSize(bufString)) {
            Dispose();
            throw new DeviceConnectionException("Invalid device buffer size response.");
        }

        var chanString = readResponse.ReadLine();
        if (!GetChannelCount(chanString)) {
            Dispose();
            throw new DeviceConnectionException("Invalid device channel count response.");
        }

        var voltagesString = readResponse.ReadLine();
        if (GetVoltages(voltagesString)) return;
        Dispose();
        throw new DeviceConnectionException("Invalid device voltages response.");
    }

    private void InitSerialPort(string SerialPort, int Bauds)
    {
        sp                 = new SerialPort(SerialPort, Bauds);
        sp.RtsEnable       = true;
        sp.DtrEnable       = true;
        sp.NewLine         = "\n";
        sp.ReadBufferSize  = 1024 * 1024;
        sp.WriteBufferSize = 1024 * 1024;

        sp.Open();
        baseStream = sp.BaseStream;

        //TODO !!!
        readResponse = new DebugStreamReader(baseStream);
        readData     = new BinaryReader(baseStream);

        var pack = new OutputPacket();
        pack.AddByte(0);
        baseStream.Write(pack.Serialize());
        baseStream.ReadTimeout = 10000;
        ParseResponse();
        baseStream.ReadTimeout = Timeout.Infinite;
    }

    private void InitNetwork(string AddressPort)
    {
        var match = regAddressPort.Match(AddressPort);

        if (match is not { Success: true })
            throw new ArgumentException("Specified address/port is invalid");

        devAddr = match.Groups[1].Value;
        var port = match.Groups[2].Value;

        if (!ushort.TryParse(port, out devPort))
            throw new ArgumentException("Specified address/port is invalid");

        tcpClient = new TcpClient();

        tcpClient.Connect(devAddr, devPort);
        baseStream = tcpClient.GetStream();

        //TODO
        readResponse = new DebugStreamReader(baseStream);
        readData     = new BinaryReader(baseStream);
        var pack = new OutputPacket();
        pack.AddByte(0);
        baseStream.Write(pack.Serialize());
        baseStream.ReadTimeout = 10000;
        ParseResponse();
        baseStream.ReadTimeout = Timeout.Infinite;
        isNetwork              = true;
    }

    private bool GetChannelCount(string? chanString)
    {
        var match = regChan.Match(chanString ?? "");
        if (!match.Success || !match.Groups[1].Success)
            return false;

        var chanStr = match.Groups[1].Value;
        if (!int.TryParse(chanStr, out var chanVal))
            return false;

        channelCount = chanVal;
        return true;
    }

    private bool GetBufferSize(string? bufString)
    {
        var match = regBuf.Match(bufString ?? "");
        if (!match.Success || !match.Groups[1].Success)
            return false;

        var bufStr = match.Groups[1].Value;
        if (!int.TryParse(bufStr, out var bufVal))
            return false;

        bufferSize = bufVal;
        return true;
    }

    private bool GetFrequency(string? freq)
    {
        var match = regFreq.Match(freq ?? "");
        if (!match.Success || !match.Groups[1].Success)
            return false;

        var freqStr = match.Groups[1].Value;
        if (!int.TryParse(freqStr, out var freqVal))
            return false;

        maxFrequency = freqVal;
        return true;
    }

    private bool GetBlastFrequency(string? blast)
    {
        var match = regBlast.Match(blast ?? "");
        if (!match.Success || !match.Groups[1].Success)
            return false;

        var freqStr = match.Groups[1].Value;
        if (!int.TryParse(freqStr, out var freqVal))
            return false;

        blastFrequency = freqVal;
        return true;
    }

    #endregion

    #region Voltage settings

    public override CaptureError SetVoltages(List<List<uint>> voltagesToSet)
    {
        if (!IsSetVoltSupported[0] || voltagesToSet.Count != 1 || voltagesToSet[0].Count != 4) return CaptureError.BadParams;

        try {
            if (capturing || baseStream == null || readResponse == null) return CaptureError.Busy;

            voltages.Clear();

            var pack = new OutputPacket();
            pack.AddByte(0x5A);
            pack.AddU32Array(voltagesToSet[0].ToArray());

            byte[] serialized = pack.Serialize();
            ByteHelper.PrintDebug(serialized);

            baseStream.Write(serialized);
            baseStream.Flush();

            baseStream.ReadTimeout = 10000;
            var result = readResponse.ReadLine();
            baseStream.ReadTimeout = Timeout.Infinite;

            if (result == "VOLTSETUP_OK") {
                Voltages = [voltagesToSet[0]];
            }

            return result switch {
                       "VOLTSETUP_OK" => CaptureError.None,
                       _              => CaptureError.UnexpectedError
                   };
        }
        catch {
            return CaptureError.HardwareError;
        }
    }

    public override CaptureError SetVoltages()
    {
        if (IsSetVoltSupported[0]) return SetVoltages(Voltages);
        return CaptureError.None;
    }

    private bool GetVoltages(string? voltString)
    {
        voltages.Clear();
        isSetVoltSupported = false;
        if (string.IsNullOrEmpty(voltString))
            // the hardware does not support controlled voltages
            return true;

        var trimmed = voltString.Trim();
        if (!trimmed.StartsWith("VOLTAGES:")) return false;
        var dataPart = trimmed["VOLTAGES:".Length..];

        var parts = dataPart.Split(',');
        if (parts.Length != 4) return false;
        List<uint> tmp = [];
        foreach (var s in parts)
            if (uint.TryParse(s, out var val))
                tmp.Add(val);
            else
                return false;

        voltages           = tmp;
        isSetVoltSupported = true;
        return true;
    }

    #endregion

    #region Capture code

    public override CaptureError StartCapture(CaptureSession            Session,
                                              Action<CaptureEventArgs>? CaptureCompletedHandler = null)
    {
        try {
            if (capturing || baseStream == null || readResponse == null)
                return CaptureError.Busy;

            // if (Session.CaptureChannels == null || Session.CaptureChannels.Length < 0)
            //     return CaptureError.BadParams;

            var requestedSamples =
                Session.PreTriggerSamples + Session.PostTriggerSamples * ((byte)Session.LoopCount + 1);

            if (!ValidateSettings(Session, requestedSamples))
                return CaptureError.BadParams;

            var mode = GetCaptureMode(Session.CaptureChannels.Select(c => c.ChannelNumber).ToArray());

            var request = ComposeRequest(Session, requestedSamples, mode);

            var pack = new OutputPacket();
            pack.AddByte(1);
            pack.AddStruct(request);

            var serialized = pack.Serialize();
            ByteHelper.PrintDebug(serialized, "start capture ->");
            baseStream.Write(serialized);
            baseStream.Flush();

            baseStream.ReadTimeout = 10000;
            var result = readResponse.ReadLine();
            baseStream.ReadTimeout = Timeout.Infinite;

            if (result != "CAPTURE_STARTED") return CaptureError.HardwareError;
            capturing = true;
            Task.Run(() => ReadCapture(Session, requestedSamples, mode, CaptureCompletedHandler));
            return CaptureError.None;
        }
        catch {
            return CaptureError.HardwareError;
        }
    }

    private void ReadCapture(CaptureSession            Session, int Samples, CaptureMode Mode,
                             Action<CaptureEventArgs>? CaptureCompletedHandler)
    {
        try {
            if (readData == null)
                throw new Exception("No data reader available");

            var length     = readData.ReadUInt32();
            var samples    = new uint[length];
            var timestamps = new ulong[Session.LoopCount == 0 || !Session.MeasureBursts ? 0 : Session.LoopCount + 2];

            BinaryReader rdData;

            if (isNetwork) {
                rdData = readData;
            }
            else {
                var bufLen = Samples * Mode switch {
                                           CaptureMode.Channels_8  => 1,
                                           CaptureMode.Channels_16 => 2,
                                           _                       => 4
                                       };

                if (Session.LoopCount == 0 || !Session.MeasureBursts)
                    bufLen += 1;
                else
                    bufLen += 1 + (Session.LoopCount + 2) * 4;

                var readBuffer = new byte[bufLen];
                var left       = readBuffer.Length;
                var pos        = 0;

                while (left > 0 && sp is { IsOpen: true }) {
                    pos  += sp.Read(readBuffer, pos, left);
                    left =  readBuffer.Length - pos;
                }

                var ms = new MemoryStream(readBuffer);
                rdData = new BinaryReader(ms);
            }

            switch (Mode) {
                case CaptureMode.Channels_8:
                    for (var buc = 0; buc < length; buc++)
                        samples[buc] = rdData.ReadByte();
                    break;
                case CaptureMode.Channels_16:
                    for (var buc = 0; buc < length; buc++)
                        samples[buc] = rdData.ReadUInt16();
                    break;
                case CaptureMode.Channels_24:
                    for (var buc = 0; buc < length; buc++)
                        samples[buc] = rdData.ReadUInt32();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(Mode), Mode, null);
            }

            var stampLength = rdData.ReadByte();

            if (stampLength > 0)
                for (var buc = 0; buc < Session.LoopCount + 2; buc++)
                    timestamps[buc] = rdData.ReadUInt32();

            List<BurstInfo> bursts = [];

            //If there are timestamps, we need to adjust them, there can be a jitter up to 1us caused
            //by the device, so we need to adjust the timestamps to be more accurate
            if (timestamps.Length > 0) {
                //First we invert the lower part of the timestamps as systick counts in decreasing order
                for (var buc = 0; buc < timestamps.Length; buc++) {
                    Debug.WriteLine(timestamps[buc].ToString("X8"));
                    var tt = timestamps[buc];
                    tt              = (tt & 0xFF000000) | (0x00FFFFFF - (tt & 0x00FFFFFF));
                    timestamps[buc] = tt;
                }

                //Next we calculate the ns per sample and the ns per burst
                var nsPerSample    = 1000000000.0 / Session.Frequency;
                var ticksPerSample = nsPerSample / 5;
                var nsPerBurst     = nsPerSample * Session.PostTriggerSamples;

                //We calculate the ticks per burst, as we know the device's CPU runs at 200Mhz we know that each
                //tick is 5ns, so we can determine how many ticks happen per burst
                var ticksPerBurst = nsPerBurst / 5;

                for (var buc = 1; buc < timestamps.Length; buc++) {
                    //In case of rollback, we need to adjust the timestamps
                    var top = timestamps[buc] < timestamps[buc - 1] ? timestamps[buc] + 0xFFFFFFFF : timestamps[buc];

                    //If the difference between the timestamps is less than the ticks per burst, we adjust the timestamps
                    if (top - timestamps[buc - 1] <= ticksPerBurst) {
                        Debug.WriteLine($"Adjusting timestamp {buc}");
                        var diff = (uint)(ticksPerBurst - (top - timestamps[buc - 1]) + ticksPerSample * 2);

                        for (var buc2 = buc; buc2 < timestamps.Length; buc2++)
                            timestamps[buc2] += (uint)diff;
                    }
                }

                //Finally we calculate the delays between each burst.
                //First timestamp is a sync timestamp, second timestamp is the end of the initial burst
                //so they are discarded
                var delays = new ulong[timestamps.Length - 2];

                for (var buc = 2; buc < timestamps.Length; buc++) {
                    //In case of rollback, we need to adjust the timestamps
                    var top = timestamps[buc] < timestamps[buc - 1] ? timestamps[buc] + 0xFFFFFFFF : timestamps[buc];
                    delays[buc - 2] = (ulong)(top - timestamps[buc - 1] - ticksPerBurst) * 5;
                    Debug.WriteLine(delays[buc - 2]);
                }

                for (var buc = 1; buc < timestamps.Length; buc++)
                    if (buc == 1) {
                        var burst = new BurstInfo {
                                                      BurstSampleStart = Session.PreTriggerSamples,
                                                      BurstSampleEnd =
                                                          Session.PreTriggerSamples + Session.PostTriggerSamples,
                                                      BurstSampleGap = 0,
                                                      BurstTimeGap   = 0
                                                  };

                        bursts.Add(burst);
                    }
                    else {
                        var burst = new BurstInfo {
                                                      BurstSampleStart =
                                                          Session.PreTriggerSamples +
                                                          Session.PostTriggerSamples * (buc - 1),
                                                      BurstSampleEnd =
                                                          Session.PreTriggerSamples + Session.PostTriggerSamples * buc,
                                                      BurstSampleGap = (ulong)(delays[buc - 2] / nsPerSample),
                                                      BurstTimeGap   = (ulong)delays[buc - 2]
                                                  };

                        bursts.Add(burst);
                    }
                //timestamps = delays;
            }


            Session.Bursts = bursts.ToArray();

            for (var buc = 0; buc < Session.CaptureChannels.Length; buc++)
                ExtractSamples(Session.CaptureChannels[buc], buc, samples);

            if (CaptureCompletedHandler != null)
                CaptureCompletedHandler(new CaptureEventArgs { Success = true, Session = Session });
            else
                CaptureCompleted?.Invoke(this, new CaptureEventArgs { Success = true, Session = Session });

            if (!isNetwork) {
                try {
                    rdData.BaseStream.Close();
                    rdData.BaseStream.Dispose();
                }
                catch {
                }

                try {
                    rdData.Close();
                    rdData.Dispose();
                }
                catch {
                }
            }

            capturing = false;
        }
        catch (Exception ex) {
            Console.Error.WriteLine(ex.ToString());
            if (!capturing)
                return;

            if (CaptureCompletedHandler != null)
                CaptureCompletedHandler(new CaptureEventArgs { Success = false, Session = Session });
            else
                CaptureCompleted?.Invoke(this, new CaptureEventArgs { Success = false, Session = Session });
        }
    }

    private static void ExtractSamples(AnalyzerChannel? channel, int ChannelIndex, uint[]? samples)
    {
        if (channel == null || samples == null)
            return;

        //int idx = channel.ChannelNumber;
        var mask = (uint)1 << ChannelIndex;
        channel.Samples = samples.Select(s => (s & mask) != 0 ? (byte)1 : (byte)0).ToArray();
    }

    private CaptureRequest ComposeRequest(CaptureSession session, int requestedSamples, CaptureMode mode)
    {
        if (session.TriggerType is TriggerType.Edge or TriggerType.Blast) {
            var request = new CaptureRequest {
                                                 triggerType     = (byte)session.TriggerType,
                                                 trigger         = (byte)session.TriggerChannel,
                                                 invertedOrCount = session.TriggerInverted ? (byte)1 : (byte)0,
                                                 channels        = new byte[32],
                                                 channelCount    = (byte)session.CaptureChannels.Length,
                                                 frequency       = (uint)session.Frequency,
                                                 preSamples      = (uint)session.PreTriggerSamples,
                                                 postSamples     = (uint)session.PostTriggerSamples,
                                                 loopCount       = (byte)session.LoopCount,
                                                 measure         = session.MeasureBursts ? (byte)1 : (byte)0,
                                                 captureMode     = (byte)mode,
                                                 voltages        = session.Voltages[0].ToArray()
                                             };

            for (var buc = 0; buc < session.CaptureChannels.Length; buc++)
                request.channels[buc] = (byte)session.CaptureChannels[buc].ChannelNumber;

            return request;
        }
        else {
            var samplePeriod = 1000000000.0 / session.Frequency;
            var delay = session.TriggerType == TriggerType.Fast
                            ? TriggerDelays.FastTriggerDelay
                            : TriggerDelays.ComplexTriggerDelay;
            var delayPeriod = 1.0 / MaxFrequency * 1000000000.0 * delay;
            var offset      = (int)Math.Round(delayPeriod / samplePeriod + 0.3, 0);

            var request = new CaptureRequest {
                                                 triggerType     = (byte)session.TriggerType,
                                                 trigger         = (byte)session.TriggerChannel,
                                                 invertedOrCount = (byte)session.TriggerBitCount,
                                                 triggerValue    = (ushort)session.TriggerPattern,
                                                 channels        = new byte[32],
                                                 channelCount    = (byte)session.CaptureChannels.Length,
                                                 frequency       = (uint)session.Frequency,
                                                 preSamples      = (uint)(session.PreTriggerSamples + offset),
                                                 postSamples     = (uint)(session.PostTriggerSamples - offset),
                                                 captureMode     = (byte)mode,
                                                 voltages        = session.Voltages[0].ToArray()
                                             };

            for (var buc = 0; buc < session.CaptureChannels.Length; buc++)
                request.channels[buc] = (byte)session.CaptureChannels[buc].ChannelNumber;

            return request;
        }
    }

    private bool ValidateSettings(CaptureSession session, int requestedSamples)
    {
        var numChan       = session.CaptureChannels.Select(c => c.ChannelNumber).ToArray();
        var captureLimits = GetLimits(numChan);

        if (session.TriggerType == TriggerType.Edge) {
            if (
                numChan.Min() < 0 ||
                numChan.Max() > ChannelCount - 1 ||
                session.TriggerChannel < 0 ||
                session.TriggerChannel > ChannelCount || //MaxChannel + 1 = ext trigger
                session.PreTriggerSamples < captureLimits.MinPreSamples ||
                session.PostTriggerSamples < captureLimits.MinPostSamples ||
                session.PreTriggerSamples > captureLimits.MaxPreSamples ||
                session.PostTriggerSamples > captureLimits.MaxPostSamples ||
                requestedSamples > captureLimits.MaxTotalSamples ||
                session.Frequency < MinFrequency ||
                session.Frequency > MaxFrequency ||
                session.LoopCount > 254
            )
                return false;
        }
        else if (session.TriggerType == TriggerType.Blast) {
            if (
                numChan.Min() < 0 ||
                numChan.Max() > ChannelCount - 1 ||
                session.TriggerChannel < 0 ||
                session.TriggerChannel > ChannelCount || //MaxChannel + 1 = ext trigger
                session.PreTriggerSamples < 0 ||
                session.PostTriggerSamples < captureLimits.MinPostSamples ||
                session.PreTriggerSamples > 0 ||
                session.PostTriggerSamples > captureLimits.MaxTotalSamples ||
                requestedSamples > captureLimits.MaxTotalSamples ||
                session.Frequency < BlastFrequency ||
                session.Frequency > BlastFrequency ||
                session.LoopCount != 0
            )
                return false;
        }
        else {
            if (
                numChan.Min() < 0 ||
                numChan.Max() > ChannelCount - 1 ||
                session.TriggerBitCount < 1 ||
                session.TriggerBitCount > (session.TriggerType == TriggerType.Complex ? 16 : 5) ||
                session.TriggerChannel < 0 ||
                session.TriggerChannel > 15 ||
                session.TriggerChannel + session.TriggerBitCount >
                (session.TriggerType == TriggerType.Complex ? 16 : 5) ||
                session.PreTriggerSamples < captureLimits.MinPreSamples ||
                session.PostTriggerSamples < captureLimits.MinPostSamples ||
                session.PreTriggerSamples > captureLimits.MaxPreSamples ||
                session.PostTriggerSamples > captureLimits.MaxPostSamples ||
                requestedSamples > captureLimits.MaxTotalSamples ||
                session.Frequency < MinFrequency ||
                session.Frequency > MaxFrequency
            )
                return false;
        }

        return true;
    }

    public override bool StopCapture()
    {
        if (!capturing)
            return false;

        capturing = false;

        try {
            if (isNetwork) {
                baseStream?.WriteByte(0xff);
                baseStream?.Flush();
                Thread.Sleep(2000);
                tcpClient?.Close();
                Thread.Sleep(1);
                tcpClient = new TcpClient();
                tcpClient.Connect(devAddr ?? throw new InvalidOperationException(), devPort);
                baseStream = tcpClient.GetStream();
            }
            else {
                sp?.Write([0xFF], 0, 1);
                sp?.BaseStream.Flush();
                Thread.Sleep(2000);
                sp?.Close();
                Thread.Sleep(1);
                sp?.Open();
                baseStream = sp?.BaseStream;
            }

            readResponse = new DebugStreamReader(baseStream ?? throw new InvalidOperationException());
            readData     = new BinaryReader(baseStream);
        }
        catch {
        }

        return true;
    }

    #endregion

    #region Bootloader-related functions

    public override bool EnterBootloader()
    {
        try {
            if (capturing || baseStream == null || readResponse == null)
                return false;

            var pack = new OutputPacket();
            pack.AddByte(4);
            baseStream.Write(pack.Serialize());
            baseStream.Flush();

            baseStream.ReadTimeout = 10000;
            var result = readResponse.ReadLine();

            return result == "RESTARTING_BOOTLOADER";
        }
        catch {
            return false;
        }
    }

    #endregion

    #region Network-related functions

    public override unsafe bool SendNetworkConfig(string AccesPointName, string Password, string ipAddress, ushort Port)
    {
        if (isNetwork || baseStream == null || readResponse == null)
            return false;

        var request = new NetConfig { Port = Port };
        var name    = Encoding.ASCII.GetBytes(AccesPointName);
        var pass    = Encoding.ASCII.GetBytes(Password);
        var addr    = Encoding.ASCII.GetBytes(ipAddress);

        Marshal.Copy(name, 0, new IntPtr(request.AccessPointName), name.Length);
        Marshal.Copy(pass, 0, new IntPtr(request.Password), pass.Length);
        Marshal.Copy(addr, 0, new IntPtr(request.IPAddress), addr.Length);

        var pack = new OutputPacket();
        pack.AddByte(2);
        pack.AddStruct(request);

        baseStream.Write(pack.Serialize());
        baseStream.Flush();

        baseStream.ReadTimeout = 5000;
        var result = readResponse.ReadLine();
        baseStream.ReadTimeout = Timeout.Infinite;

        return result == "SETTINGS_SAVED";
    }

    public override string? GetVoltageStatus()
    {
        if (!isNetwork)
            return "UNSUPPORTED";

        if (baseStream == null || readResponse == null)
            return "DISCONNECTED";

        var pack = new OutputPacket();
        pack.AddByte(3);

        baseStream.Write(pack.Serialize());
        baseStream.Flush();

        baseStream.ReadTimeout = Timeout.Infinite;
        var result = readResponse.ReadLine();
        baseStream.ReadTimeout = Timeout.Infinite;

        return result;
    }

    #endregion

    public bool Blink()
    {
        if (isNetwork)
            return false;

        var pack = new OutputPacket();
        pack.AddByte(5);

        if (baseStream != null) {
            baseStream.Write(pack.Serialize());
            baseStream.Flush();

            baseStream.ReadTimeout = 10000;
        }

        if (readResponse == null) return false;
        var result = readResponse.ReadLine();
        return result == "BLINKON";
    }

    public bool StopBlink()
    {
        if (isNetwork)
            return false;

        var pack = new OutputPacket();
        pack.AddByte(6);

        if (baseStream != null) {
            baseStream.Write(pack.Serialize());
            baseStream.Flush();

            baseStream.ReadTimeout = 10000;
        }

        if (readResponse == null) return false;
        var result = readResponse.ReadLine();
        return result == "BLINKOFF";
    }

    #region IDisposable implementation

    public override void Dispose()
    {
        try {
            sp?.Close();
            sp?.Dispose();
        }
        catch {
        }

        try {
            tcpClient?.Close();
            tcpClient?.Dispose();
        }
        catch {
        }

        try {
            baseStream?.Close();
            baseStream?.Dispose();
        }
        catch {
        }

        try {
            readData?.Close();
            readData?.Dispose();
        }
        catch {
        }

        try {
            readResponse?.Close();
            readResponse?.Dispose();
        }
        catch {
        }

        sp         = null;
        baseStream = null;
        readData   = null;
        readData   = null;

        CaptureCompleted = null;
    }

    #endregion
}
