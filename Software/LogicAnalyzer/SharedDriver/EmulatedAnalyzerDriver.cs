using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SharedDriver;

public class EmulatedAnalyzerDriver : AnalyzerDriverBase
{
    public override string? DeviceVersion => version;

    public override int MaxFrequency => 200000000;

    public override int ChannelCount => channelCount;

    public override int BufferSize => 1024 * 1024;

    public override int BlastFrequency => throw new NotImplementedException();

    public override AnalyzerDriverType DriverType => AnalyzerDriverType.Emulated;

    public override bool IsNetwork => false;

    public override bool IsCapturing => false;

    public override List<List<uint>> Voltages { get; set; } = [];

    public override List<bool> IsSetVoltSupported {
        get {
            List<bool> tmp = [];
            for (var i = 0; i < deviceCount; i++) tmp.Add(false);
            return tmp;
        }
        set => throw new NotSupportedException("Set via constructor or specific methods only");
    }

    public override event EventHandler<CaptureEventArgs>? CaptureCompleted;

    private int    deviceCount;
    private int    channelCount;
    private string version;

    public EmulatedAnalyzerDriver(int DeviceCount)
    {
        deviceCount  = DeviceCount;
        channelCount = deviceCount * 24;
        version      = $"EMULATED_ANALIZER_{DeviceCount}_DEVICES";
    }

    public override CaptureError StartCapture(CaptureSession            Session,
                                              Action<CaptureEventArgs>? CaptureCompletedHandler = null)
    {
        return CaptureError.HardwareError;
    }

    public override bool StopCapture()
    {
        return false;
    }

    public override bool EnterBootloader()
    {
        return false;
    }

    public override CaptureError SetVoltages(List<List<uint>> voltagesToSet)
    {
        return CaptureError.BadParams;
    }

    public override CaptureError SetVoltages()
    {
        return CaptureError.BadParams;
    }

    protected override CaptureMode GetCaptureMode(int[] Channels)
    {
        var split      = SplitChannelsPerDevice(Channels);
        var maxChannel = split.Select(c => c.DefaultIfEmpty(0).Max()).DefaultIfEmpty(0).Max();
        return maxChannel < 8 ? CaptureMode.Channels_8 :
               maxChannel < 16 ? CaptureMode.Channels_16 : CaptureMode.Channels_24;
    }

    private int[][] SplitChannelsPerDevice(int[] Channels)
    {
        var channelsPerDevice = new List<int[]>();

        for (var buc = 0; buc < deviceCount; buc++) {
            var firstChan = buc * 24;
            var lastChan  = (buc + 1) * 24;

            var devChan = Channels.Where(c => c >= firstChan && c < lastChan).Select(c => c - firstChan).ToArray();
            channelsPerDevice.Add(devChan);
        }

        return channelsPerDevice.ToArray();
    }

    public override CaptureLimits GetLimits(int[] Channels)
    {
        var split  = SplitChannelsPerDevice(Channels);
        var limits = Enumerable.Range(0, deviceCount).Select(i => base.GetLimits(split[i])).ToArray();

        var minimalLimits = new CaptureLimits {
                                                  MinPreSamples  = limits.Max(l => l.MinPreSamples),
                                                  MaxPreSamples  = limits.Min(l => l.MaxPreSamples),
                                                  MinPostSamples = limits.Max(l => l.MinPostSamples),
                                                  MaxPostSamples = limits.Min(l => l.MaxPostSamples)
                                              };

        return minimalLimits;
    }
}