using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace SharedDriver;

public abstract class AnalyzerDriverBase : IDisposable
{
    #region Public Properties

    public abstract string?            DeviceVersion      { get; }
    public abstract int                BlastFrequency     { get; }
    public abstract int                MaxFrequency       { get; }
    public virtual  int                MinFrequency       => MaxFrequency * 2 / 65535;
    public abstract int                ChannelCount       { get; }
    public abstract int                BufferSize         { get; }
    public abstract AnalyzerDriverType DriverType         { get; }
    public abstract bool               IsNetwork          { get; }
    public abstract bool               IsCapturing        { get; }
    public          object?            Tag                { get; set; }
    public abstract List<List<uint>>   Voltages           { get; set; }
    public abstract List<bool>         IsSetVoltSupported { get; set; }

    #endregion

    #region Events

    public abstract event EventHandler<CaptureEventArgs>? CaptureCompleted;

    #endregion

    #region Capture Methods

    public abstract CaptureError StartCapture(CaptureSession            Session,
                                              Action<CaptureEventArgs>? CaptureCompletedHandler = null);

    public abstract bool StopCapture();
    public abstract bool EnterBootloader();

    #endregion

    #region Voltage setting

    public abstract CaptureError SetVoltages(List<List<uint>> voltagesToSet);
    public abstract CaptureError SetVoltages();

    #endregion

    #region Device info

    protected virtual CaptureMode GetCaptureMode(int[] Channels)
    {
        var maxChannel = Channels.DefaultIfEmpty(0).Max();
        return maxChannel < 8 ? CaptureMode.Channels_8 :
               maxChannel < 16 ? CaptureMode.Channels_16 : CaptureMode.Channels_24;
    }

    public virtual CaptureLimits GetLimits(int[] Channels)
    {
        var mode = GetCaptureMode(Channels);

        var totalSamples = BufferSize / (mode == CaptureMode.Channels_8 ? 1 : mode == CaptureMode.Channels_16 ? 2 : 4);

        var limits = new CaptureLimits {
                                           MinPreSamples  = 2,
                                           MaxPreSamples  = totalSamples / 10,
                                           MinPostSamples = 2,
                                           MaxPostSamples = totalSamples - 2
                                       };

        return limits;
    }

    public virtual AnalyzerDeviceInfo GetDeviceInfo()
    {
        List<CaptureLimits> limits = [
                                         GetLimits(Enumerable.Range(0, 7).ToArray()),
                                         GetLimits(Enumerable.Range(0, 15).ToArray()),
                                         GetLimits(Enumerable.Range(0, 23).ToArray())
                                     ];

        return new AnalyzerDeviceInfo {
                                          Name             = DeviceVersion ?? "Unknown",
                                          MaxFrequency     = MaxFrequency,
                                          BlastFrequency   = BlastFrequency,
                                          Channels         = ChannelCount,
                                          BufferSize       = BufferSize,
                                          ModeLimits       = limits.ToArray(),
                                          Voltages         = Voltages,
                                          SetVoltSupported = IsSetVoltSupported
                                      };
    }

    #endregion

    #region Network Methods

    public virtual string? GetVoltageStatus()
    {
        return "UNSUPPORTED";
    }

    public virtual bool SendNetworkConfig(string AccesPointName, string Password, string IPAddress, ushort Port)
    {
        return false;
    }

    #endregion

    #region IDisposable Implementation

    public virtual void Dispose()
    {
    }

    #endregion

    #region Protected types

    protected class OutputPacket
    {
        private readonly List<byte> dataBuffer = [];

        public void AddU32Array(uint[]? arr)
        {
            if (arr == null || arr.Length == 0) return;

            ReadOnlySpan<byte> byteSpan = MemoryMarshal.AsBytes(arr.AsSpan());
            dataBuffer.Capacity += arr.Length * 4;
            dataBuffer.AddRange(byteSpan);
        }

        public void AddU32(uint val)
        {
            // Little Endian serialization (Standard for PC/Intel)
            dataBuffer.Add((byte)(val & 0xFF));
            dataBuffer.Add((byte)((val >> 8) & 0xFF));
            dataBuffer.Add((byte)((val >> 16) & 0xFF));
            dataBuffer.Add((byte)((val >> 24) & 0xFF));
        }

        public void AddByte(byte newByte)
        {
            dataBuffer.Add(newByte);
        }

        public void AddBytes(IEnumerable<byte> newBytes)
        {
            dataBuffer.AddRange(newBytes);
        }

        public void AddString(string newString)
        {
            dataBuffer.AddRange(Encoding.ASCII.GetBytes(newString));
        }

        public void AddStruct(object newStruct)
        {
            var rawSize = Marshal.SizeOf(newStruct);
            var buffer  = Marshal.AllocHGlobal(rawSize);
            Marshal.StructureToPtr(newStruct, buffer, false);
            var rawDatas = new byte[rawSize];
            Marshal.Copy(buffer, rawDatas, 0, rawSize);
            Marshal.FreeHGlobal(buffer);
            dataBuffer.AddRange(rawDatas);
        }

        public void Clear()
        {
            dataBuffer.Clear();
        }

        public byte[] Serialize()
        {
            var finalData = new List<byte> {
                                               0x55,
                                               0xAA
                                           };

            foreach (var t in dataBuffer)
                if (t is 0xAA or 0x55 or 0xF0) {
                    finalData.Add(0xF0);
                    finalData.Add((byte)(t ^ 0xF0));
                }
                else {
                    finalData.Add(t);
                }


            finalData.Add(0xAA);
            finalData.Add(0x55);

            return finalData.ToArray();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    protected struct CaptureRequest
    {
        public byte   triggerType;
        public byte   trigger;
        public byte   invertedOrCount;
        public UInt16 triggerValue;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 24)]
        public byte[] channels;

        public byte   channelCount;
        public UInt32 frequency;
        public UInt32 preSamples;
        public UInt32 postSamples;
        public byte   loopCount;
        public byte   measure;
        public byte   captureMode;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public uint[] voltages;
    }

    [StructLayout(LayoutKind.Sequential)]
    protected unsafe struct NetConfig
    {
        public fixed byte   AccessPointName[33];
        public fixed byte   Password[64];
        public fixed byte   IPAddress[16];
        public       UInt16 Port;
    }

    #endregion
}

public class AnalyzerDeviceInfo
{
    public required string           Name             { get; set; }
    public          int              MaxFrequency     { get; set; }
    public          int              BlastFrequency   { get; set; }
    public          int              Channels         { get; set; }
    public          int              BufferSize       { get; set; }
    public required CaptureLimits[]  ModeLimits       { get; set; }
    public required List<List<uint>> Voltages         { get; set; }
    public required List<bool>       SetVoltSupported { get; set; }
}

public enum CaptureMode
{
    Channels_8  = 0,
    Channels_16 = 1,
    Channels_24 = 2
}

public class CaptureEventArgs : EventArgs
{
    public          bool           Success { get; set; }
    public required CaptureSession Session { get; set; }
}

public enum AnalyzerDriverType
{
    Serial,
    Network,
    Multi,
    Emulated
}

public enum CaptureError
{
    None,
    Busy,
    BadParams,
    HardwareError,
    UnexpectedError
}