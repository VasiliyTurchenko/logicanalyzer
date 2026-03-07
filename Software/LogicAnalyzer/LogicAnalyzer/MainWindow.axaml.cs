#define VOLT_DEBUG

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LogicAnalyzer.Classes;
using LogicAnalyzer.Controls;
using LogicAnalyzer.Dialogs;
using LogicAnalyzer.Extensions;
using LogicAnalyzer.Interfaces;
using Newtonsoft.Json;
using SharedDriver;
using SigrokDecoderBridge;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LogicAnalyzer;

public partial class MainWindow : PersistableWindowBase
{
    private AnalyzerDriverBase? driver;
    private CaptureSession?     session;

    private readonly SigrokProvider? decoderProvider;
    public static    MainWindow?     Instance { get; private set; }

    private IEnumerable<byte[]>? copiedSamples;

    private MenuItem? mnuRepeatAnalysis;

    private AnalysisSettings? analysisSettings;

    //bool preserveSamples = false;
    private readonly Timer tmrPower;
    private readonly Timer tmrHideSamples;

    private readonly List<ISampleDisplay> sampleDisplays = [];
    private readonly List<IRegionDisplay> regionDisplays = [];
    private readonly List<IMarkerDisplay> markerDisplays = [];

    private List<KnownDevice> knownDevices       = [];
    private KnownDevice?      currentKnownDevice = null;

    public enum VoltSetAction
    {
        ActionNone        = 1,
        ActionUpdNow      = 2,
        ActionWithCapture = 3
    }

    public MainWindow()
    {
        Instance = this;
        InitializeComponent();
        btnRefresh.Click   += btnRefresh_Click;
        btnOpenClose.Click += btnOpenClose_Click;
        btnRepeat.Click    += btnRepeat_Click;
        btnCapture.Click   += btnCapture_Click;
        btnAbort.Click     += btnAbort_Click;

        sampleMarker.RegionCreated      += sampleMarker_RegionCreated;
        sampleMarker.RegionDeleted      += sampleMarker_RegionDeleted;
        sampleMarker.UserMarkerSelected += SampleMarker_UserMarkerSelected;

        sampleMarker.MeasureSamples  += SampleMarker_MeasureSamples;
        sampleMarker.ShiftSamples    += SampleMarker_ShiftSamples;
        sampleMarker.SamplesCutted   += SampleMarker_SamplesCutted;
        sampleMarker.SamplesCopied   += SampleMarker_SamplesCopied;
        sampleMarker.SamplesPasted   += SampleMarker_SamplesPasted;
        sampleMarker.SamplesInserted += SampleMarker_SamplesInserted;
        sampleMarker.SamplesDeleted  += SampleMarker_SamplesDeleted;

        samplePreviewer.PinnedChanged += SamplePreviewer_PinnedChanged;

        sampleViewer.PointerWheelChanged    += SampleViewer_PointerWheelChanged;
        tkInScreen.PointerWheelChanged      += TkInScreen_PointerWheelChanged;
        scrSamplePos.PointerWheelChanged    += ScrSamplePos_PointerWheelChanged;
        samplePreviewer.PointerWheelChanged += ScrSamplePos_PointerWheelChanged;

        lblInfo.PointerPressed       += LblInfo_PointerPressed;
        lblBootloader.PointerPressed += LblBootloader_PointerPressed;
        lblForget.PointerPressed     += LblForget_PointerPressed;

        channelViewer.ChannelClick             += ChannelViewer_ChannelClick;
        channelViewer.ChannelVisibilityChanged += ChannelViewer_ChannelVisibilityChanged;
        tkInScreen.PropertyChanged             += tkInScreen_ValueChanged;
        scrSamplePos.Scroll                    += scrSamplePos_ValueChanged;
        scrSamplePos.PointerEntered            += ScrSamplePos_PointerEnter;
        scrSamplePos.PointerExited             += ScrSamplePos_PointerLeave;
        mnuNew.Click                           += MnuNew_Click;
        mnuOpen.Click                          += mnuOpen_Click;
        mnuSave.Click                          += mnuSave_Click;
        mnuExit.Click                          += MnuExit_Click;
        mnuExport.Click                        += MnuExport_Click;
        mnuNetSettings.Click                   += MnuNetSettings_Click;
        mnuVoltSettings.Click                  += mnuVoltSettings_Click;
        mnuDocs.Click                          += MnuDocs_Click;
        mnuAbout.Click                         += MnuAbout_Click;
        AddHandler(KeyDownEvent, MainWindow_KeyDown, handledEventsToo: true);

        tmrPower = new Timer((o) => { Dispatcher.UIThread.InvokeAsync(GetPowerStatus); });

        tmrHideSamples = new Timer((o) => {
            Dispatcher.UIThread.InvokeAsync(() => {
                if (!samplePreviewer.Pinned)
                    samplePreviewer.IsVisible = false;
            });
        });

        Closed += (o, e) => { decoderProvider?.Dispose(); };

        sampleDisplays.Add(sampleViewer);
        sampleDisplays.Add(samplePreviewer);
        sampleDisplays.Add(annotationsViewer);
        sampleDisplays.Add(sampleMarker);

        markerDisplays.Add(sampleViewer);
        markerDisplays.Add(annotationsViewer);

        regionDisplays.Add(sampleViewer);
        regionDisplays.Add(sampleMarker);
        regionDisplays.Add(annotationsViewer);

        Task.Run(LoadKnownDevices);

        RefreshPorts();
        try {
            decoderProvider = new SigrokProvider();
            sgManager.Initialize(decoderProvider);
            sgManager.DecodingComplete += SgManager_DecodingComplete;
        }
        catch {
            _ = this.ShowError("Error loading decoders.",
                               "Cannot load Sigrok decoders. Make sure Python is installed on your computer. If, despite being installed, you still have problems, you can specify the path to the Python library in \"python.cfg\".");
        }
    }

    private async void LblForget_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        try {
            if (currentKnownDevice == null) return;
            if (!await this.ShowConfirm("Forget device", "Are you sure you want to forget this device?")) return;
            knownDevices.Remove(currentKnownDevice);
            currentKnownDevice = null;
            AppSettingsManager.PersistSettings("knownDevices.json", knownDevices);
            lblForget.IsVisible = false;
            if (driver != null)
                btnOpenClose_Click(sender, e);
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private void LoadKnownDevices()
    {
        var _knownDevices = AppSettingsManager.GetSettings<List<KnownDevice>>("knownDevices.json");

        if (_knownDevices != null)
            knownDevices = knownDevices;
    }

    private async void LblBootloader_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        try {
            if (driver == null || driver.IsCapturing) return;
            if (!await this.ShowConfirm("Bootloader",
                                        "Are you sure you want to put the device in bootloader mode?")) return;
            if (driver.EnterBootloader()) {
                driver.Dispose();
                driver                  = null;
                lblConnectedDevice.Text = "< None >";
                ddPorts.IsEnabled       = true;
                btnRefresh.IsEnabled    = true;
                btnOpenClose.Content    = "Open device";
                RefreshPorts();
                btnCapture.IsEnabled  = false;
                btnRepeat.IsEnabled   = false;
                mnuSettings.IsEnabled = false;
                tmrPower.Change(Timeout.Infinite, Timeout.Infinite);
                await this.ShowInfo("Bootloader", "Device entered bootloader mode.");
            }
            else {
                await this.ShowError("Bootloader",
                                     "Error entering bootloader mode. Device may need to be disconnected.");
            }
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private async void LblInfo_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        try {
            if (driver == null) return;
            var dlg = new AnalyzerInfoDialog();
            dlg.Initialize(driver);
            await dlg.ShowDialog(this);

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                e.Pointer.Capture(null);
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private void ScrSamplePos_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        switch (e.Delta.Y) {
            case > 0: {
                var currentVal = scrSamplePos.Value;
                var newVal     = (int)(currentVal - scrSamplePos.Maximum / 20);

                if (newVal < 0)
                    newVal = 0;

                updateSamplesInDisplay(newVal, (int)tkInScreen.Value);
                break;
            }
            case < 0: {
                var currentVal = scrSamplePos.Value;
                var newVal     = (int)(currentVal + scrSamplePos.Maximum / 20);

                if (newVal > scrSamplePos.Maximum)
                    newVal = (int)scrSamplePos.Maximum;

                updateSamplesInDisplay(newVal, (int)tkInScreen.Value);
                break;
            }
        }
    }

    private void SampleViewer_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        switch (e.KeyModifiers) {
            case KeyModifiers.Shift: {
                e.Handled = true;

                switch (e.Delta.Y) {
                    case > 0: {
                        var currentVal = tkInScreen.Value;
                        var newVal     = (int)currentVal * 2;

                        if (newVal > tkInScreen.Maximum)
                            newVal = (int)tkInScreen.Maximum;


                        updateSamplesInDisplay((int)scrSamplePos.Value, newVal);
                        break;
                    }
                    case < 0: {
                        var currentVal = tkInScreen.Value;
                        var newVal     = (int)currentVal / 2;

                        if (newVal < tkInScreen.Minimum)
                            newVal = (int)tkInScreen.Minimum;

                        updateSamplesInDisplay((int)scrSamplePos.Value, newVal);
                        break;
                    }
                }

                break;
            }
            case KeyModifiers.Control: {
                e.Handled = true;

                if (e.Delta.Y > 0) {
                    var increment    = tkInScreen.Value / 4.0;
                    var currentValue = scrSamplePos.Value;
                    currentValue += (int)increment;

                    if (currentValue > scrSamplePos.Maximum)
                        currentValue = (int)scrSamplePos.Maximum;

                    updateSamplesInDisplay((int)currentValue, (int)tkInScreen.Value);
                }
                else if (e.Delta.Y < 0) {
                    var increment    = tkInScreen.Value / 4.0;
                    var currentValue = scrSamplePos.Value;
                    currentValue -= (int)increment;

                    if (currentValue < 0)
                        currentValue = 0;

                    updateSamplesInDisplay((int)currentValue, (int)tkInScreen.Value);
                }

                break;
            }
            case KeyModifiers.None:
            case KeyModifiers.Alt:
            case KeyModifiers.Meta:
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private void SamplePreviewer_PinnedChanged(object? sender, SamplePreviewer.PinnedEventArgs e)
    {
        if (e.Pinned) {
            tmrHideSamples.Change(Timeout.Infinite, Timeout.Infinite);
            samplePreviewer.IsVisible = true;
            grdContent.Margin         = new Thickness(0, 0, 0, samplePreviewer.Bounds.Height);
        }
        else {
            tmrHideSamples.Change(Timeout.Infinite, Timeout.Infinite);
            samplePreviewer.IsVisible = false;
            grdContent.Margin         = new Thickness(0);
        }
    }

    private void ChannelViewer_ChannelVisibilityChanged(object? sender, EventArgs e)
    {
        UpdateVisibility();
    }

    private void Visibility_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (session?.CaptureChannels == null)
            return;

        foreach (var channel in session.CaptureChannels)
            channel.Hidden = false;

        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        channelViewer.UpdateChannelVisibility();
        sampleViewer.InvalidateVisual();
    }

    private void TkInScreen_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y > 0)
            tkInScreen.Value                     = Math.Min(tkInScreen.Maximum, tkInScreen.Value * 1.5);
        else if (e.Delta.Y < 0) tkInScreen.Value = Math.Max(tkInScreen.Minimum, tkInScreen.Value / 1.5);
    }

    private void SgManager_DecodingComplete(object? sender, SigrokDecoderManager.DecodingEventArgs e)
    {
        annotationsViewer.BeginUpdate();

        annotationsViewer.ClearAnnotations();

        if (e.Annotations != null && e.Annotations.Any())
            foreach (var grp in e.Annotations)
                annotationsViewer.AddAnnotationsGroup(grp);

        annotationsViewer.EndUpdate();
    }

    private async void ChannelViewer_ChannelClick(object? sender, ChannelEventArgs e)
    {
        var txt = sender as TextBlock;

        if (txt == null)
            return;

        var chan = e.Channel;

        if (chan == null)
            return;

        var picker = new ColorPickerDialog();

        if (chan.ChannelColor != null)
            picker.PickerColor = Color.FromUInt32(chan.ChannelColor.Value);
        else
            picker.PickerColor = AnalyzerColors.GetColor(chan.ChannelNumber);

        var color = await picker.ShowDialog<Color?>(this);

        if (color == null)
            return;

        chan.ChannelColor = color.Value.ToUInt32();
        txt.Foreground    = GraphicObjectsCache.GetBrush(color.Value);
        samplePreviewer.UpdateSamples(channelViewer.Channels, session.TotalSamples);
        sampleViewer.InvalidateVisual();
    }

    private async void MnuAbout_Click(object? sender, RoutedEventArgs e)
    {
        var aboutDialog = new AboutDialog();
        await aboutDialog.ShowDialog(this);
    }

    private async void MnuDocs_Click(object? sender, RoutedEventArgs e)
    {
        try {
            OpenUrl("https://github.com/gusmanb/logicanalyzer/wiki");
        }
        catch {
            await this.ShowError("Cannot open page.",
                                 "Cannot start the default browser. You can access the online documentation in https://github.com/gusmanb/logicanalyzer/wiki");
        }
    }

    private static void OpenUrl(string url)
    {
        try {
            Process.Start(url);
        }
        catch {
            // hack because of this: https://github.com/dotnet/corefx/issues/10361
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
                url = url.Replace("&", "^&");
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) {
                Process.Start("xdg-open", url);
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) {
                Process.Start("open", url);
            }
            else {
                throw;
            }
        }
    }

    private void MainWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.Control)
            switch (e.Key) {
                case Key.Left: {
                    var currentVal = scrSamplePos.Value;
                    var maxVal     = sampleViewer.VisibleSamples;
                    var newVal     = (int)currentVal - maxVal / 10;

                    if (newVal < 0)
                        newVal = 0;

                    updateSamplesInDisplay(newVal, (int)tkInScreen.Value);
                }
                    break;
                case Key.Right: {
                    var currentVal = scrSamplePos.Value;
                    var maxVal     = sampleViewer.VisibleSamples;
                    var newVal     = (int)currentVal + maxVal / 10;

                    if (newVal > scrSamplePos.Maximum)
                        newVal = (int)scrSamplePos.Maximum;

                    updateSamplesInDisplay(newVal, (int)tkInScreen.Value);
                }
                    break;
                case Key.Down: {
                    var currentVal = scrSamplePos.Value;
                    var maxVal     = sampleViewer.VisibleSamples;
                    var newVal     = (int)currentVal - maxVal;

                    if (newVal < 0)
                        newVal = 0;

                    updateSamplesInDisplay(newVal, (int)tkInScreen.Value);
                }
                    break;
                case Key.Up: {
                    var currentVal = scrSamplePos.Value;
                    var maxVal     = sampleViewer.VisibleSamples;
                    var newVal     = (int)currentVal + maxVal;

                    if (newVal > scrSamplePos.Maximum)
                        newVal = (int)scrSamplePos.Maximum;

                    updateSamplesInDisplay(newVal, (int)tkInScreen.Value);
                }
                    break;
            }
        else if (e.KeyModifiers == KeyModifiers.Shift)
            switch (e.Key) {
                case Key.Left: {
                    var currentVal = scrSamplePos.Value;
                    var newVal     = (int)currentVal - 1;

                    if (newVal < 0)
                        newVal = 0;

                    updateSamplesInDisplay(newVal, (int)tkInScreen.Value);
                }
                    break;
                case Key.Right: {
                    var currentVal = scrSamplePos.Value;
                    var newVal     = (int)currentVal + 1;

                    if (newVal > scrSamplePos.Maximum)
                        newVal = (int)scrSamplePos.Maximum;

                    updateSamplesInDisplay(newVal, (int)tkInScreen.Value);
                }
                    break;
            }
    }

    private async void SampleMarker_ShiftSamples(object? sender, EventArgs e)
    {
        try {
            var dlg = new ShiftChannelsDialog();
            Debug.Assert(session != null, nameof(session) + " != null");
            dlg.Initialize(channelViewer.Channels, session.TotalSamples - 1);

            if (!await dlg.ShowDialog<bool>(this)) return;

            foreach (var channel in dlg.ShiftedChannels) {
                var samples = channel.Samples;

                if (samples == null)
                    continue;

                var idx = Array.IndexOf(channelViewer.Channels, channel);

                var shiftedSamples = new List<byte>();

                if (dlg.ShiftDirection == ShiftDirection.Left) {
                    shiftedSamples.AddRange(samples.Skip(dlg.ShiftAmmount));

                    switch (dlg.ShiftMode) {
                        case ShiftMode.Low:
                            shiftedSamples.AddRange(Enumerable.Range(0, dlg.ShiftAmmount).Select(c => (byte)0));
                            break;
                        case ShiftMode.High:
                            shiftedSamples.AddRange(Enumerable.Range(0, dlg.ShiftAmmount).Select(c => (byte)1));
                            break;
                        case ShiftMode.Rotate:
                        default:
                            shiftedSamples.AddRange(samples.Take(dlg.ShiftAmmount));
                            break;
                    }
                }
                else {
                    switch (dlg.ShiftMode) {
                        case ShiftMode.Low:
                            shiftedSamples.AddRange(Enumerable.Range(0, dlg.ShiftAmmount).Select(c => (byte)0));
                            break;
                        case ShiftMode.High:
                            shiftedSamples.AddRange(Enumerable.Range(0, dlg.ShiftAmmount).Select(c => (byte)1));
                            break;
                        case ShiftMode.Rotate:
                        default:
                            shiftedSamples.AddRange(samples.Skip(samples.Length - dlg.ShiftAmmount));
                            break;
                    }

                    shiftedSamples.AddRange(samples.Take(samples.Length - dlg.ShiftAmmount));
                }

                channel.Samples = shiftedSamples.ToArray();
            }

            sampleViewer.BeginUpdate();
            sampleViewer.EndUpdate();
            samplePreviewer.UpdateSamples(channelViewer.Channels, session.TotalSamples);
            samplePreviewer.ViewPosition = sampleViewer.FirstSample;
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private async void MnuNew_Click(object? sender, RoutedEventArgs e)
    {
        try {
            var dlg = new CaptureDialog();
            var drv = new EmulatedAnalyzerDriver(5);
            dlg.Initialize(drv);

            if (!await dlg.ShowDialog<bool>(this)) return;

            var stn      = dlg.SelectedSettings;
            if (stn != null) {
                var channels = stn.CaptureChannels.Select(c => c.ChannelNumber).ToArray();
                var names    = stn.CaptureChannels.Select(c => c.ChannelName).ToArray();
                var limits   = drv.GetLimits(channels);

                var dlgCreate = new CreateSamplesDialog {
                                                            InsertMode = false
                                                        };
                dlgCreate.Initialize(
                                     channels,
                                     names,
                                     stn.PreTriggerSamples + stn.PostTriggerSamples,
                                     stn.PreTriggerSamples + stn.PostTriggerSamples);

                var samples = await dlgCreate.ShowDialog<byte[][]?>(this);

                if (samples == null)
                    return;

                session = stn;
                driver  = drv;

                for (var chan = 0; chan < stn.CaptureChannels.Length; chan++)
                    stn.CaptureChannels[chan].Samples = samples[chan];

                updateChannels();

                scrSamplePos.Maximum = samples.Length - 1;
                updateSamplesInDisplay(sampleViewer.FirstSample, sampleViewer.VisibleSamples);

                mnuSave.IsEnabled   = true;
                mnuExport.IsEnabled = true;

                clearRegions();

                updateSamplesInDisplay(Math.Max(session.PreTriggerSamples - 10, 0), Math.Min(100, samples.Length / 10));
            }

            LoadInfo();
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private async void SampleMarker_SamplesPasted(object? sender, SampleEventArgs e)
    {
        try {
            Debug.Assert(session != null, nameof(session) + " != null");
            if (e.Sample > session.TotalSamples) {
                await this.ShowError("Out of range", "Cannot paste samples beyond the end of the sample range.");
                return;
            }

            if (copiedSamples != null)
                await InsertSamples(e.Sample, copiedSamples);
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private async void SampleMarker_SamplesInserted(object? sender, SampleEventArgs e)
    {
        try {
            if (driver == null)
                return;

            Debug.Assert(session != null, nameof(session) + " != null");
            if (e.Sample > session.TotalSamples) {
                await this.ShowError("Out of range", "Cannot insert samples beyond the end of the sample range.");
                return;
            }

            var channels = session.CaptureChannels.Select(c => c.ChannelNumber).ToArray();
            var names    = session.CaptureChannels.Select(c => c.ChannelName).ToArray();

            var dlgCreate = new CreateSamplesDialog {
                                                        InsertMode = true
                                                    };
            dlgCreate.Initialize(
                                 channels,
                                 names,
                                 driver.GetLimits(channels).MaxTotalSamples - session.TotalSamples,
                                 10);

            var samples = await dlgCreate.ShowDialog<byte[][]?>(this);

            if (samples == null)
                return;

            await InsertSamples(e.Sample, samples);
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private async Task InsertSamples(int sample, IEnumerable<byte[]> newSamples)
    {
        if (driver == null)
            return;

        Debug.Assert(session != null, nameof(session) + " != null");
        var chans      = session.CaptureChannels.Select(c => c.ChannelNumber).ToArray();
        var maxSamples = driver.GetLimits(chans).MaxTotalSamples;

        var nCount = newSamples.First().Count();

        var total = session.TotalSamples + nCount;

        if (session.TotalSamples + newSamples.First().Length > maxSamples) {
            await this.ShowError("Error", $"Total samples exceed the maximum permitted for this mode ({maxSamples}).");
            return;
        }

        for (var chan = 0; chan < session.CaptureChannels.Length; chan++) {
            var channel  = session.CaptureChannels[chan];
            var cSamples = channel.Samples;

            if (cSamples == null)
                continue;

            var nsList = new List<byte>();
            nsList.AddRange(cSamples.Take(sample));
            nsList.AddRange(newSamples.Skip(chan).First());
            nsList.AddRange(cSamples.Skip(sample));
            channel.Samples = nsList.ToArray();
        }

        var regions      = sampleViewer.Regions;
        var finalRegions = new List<SampleRegion>();

        var preSamples = sample <= session.PreTriggerSamples
                             ? session.PreTriggerSamples + nCount
                             : session.PreTriggerSamples;

        foreach (var region in regions) {
            var minRegion = Math.Min(region.FirstSample, region.LastSample);
            var maxRegion = Math.Max(region.FirstSample, region.LastSample);

            if (minRegion < sample && maxRegion >= sample) {
                region.LastSample += nCount;
            }
            else if (maxRegion > sample) {
                region.FirstSample += nCount;
                region.LastSample  += nCount;
            }

            finalRegions.Add(region);
        }

        UpdateSamples(sample, total, preSamples, finalRegions);
    }

    private async void SampleMarker_SamplesCopied(object? sender, SamplesEventArgs e)
    {
        try {
            Debug.Assert(session != null, nameof(session) + " != null");
            if (e.FirstSample + e.SampleCount > session.TotalSamples) {
                await this.ShowError("Out of range", "Selected range outside of the sample bounds.");
                return;
            }

            copiedSamples =
                session.CaptureChannels.Select(c => (c.Samples ?? throw new InvalidOperationException())
                                                    .Skip(e.FirstSample).Take(e.SampleCount).ToArray());
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private async void SampleMarker_SamplesCutted(object? sender, SamplesEventArgs e)
    {
        try {
            Debug.Assert(session != null, nameof(session) + " != null");
            if (e.FirstSample + e.SampleCount > session.TotalSamples) {
                await this.ShowError("Out of range", "Selected range outside of the sample bounds.");
                return;
            }

            copiedSamples =
                session.CaptureChannels.Select(c => (c.Samples ?? throw new InvalidOperationException())
                                                    .Skip(e.FirstSample).Take(e.SampleCount).ToArray());
            DeleteSamples(e);
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private async void SampleMarker_SamplesDeleted(object? sender, SamplesEventArgs e)
    {
        try {
            Debug.Assert(session != null, nameof(session) + " != null");
            if (e.FirstSample >= session.TotalSamples) {
                await this.ShowError("Out of range", "Selected range outside of the sample bounds.");
                return;
            }

            DeleteSamples(e);
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private void DeleteSamples(SamplesEventArgs e)
    {
        var lastSample    = e.FirstSample + e.SampleCount - 1;
        var triggerSample = sampleViewer.PreSamples - 1;

        Debug.Assert(session != null, nameof(session) + " != null");
        var nCount = session.TotalSamples - (e.SampleCount + 1); //+1?

        foreach (var channel in session.CaptureChannels) {
            var cSamples = channel.Samples;

            if (cSamples == null)
                continue;

            var finalSamples = new List<byte>();
            finalSamples.AddRange(cSamples.Take(e.FirstSample));
            finalSamples.AddRange(cSamples.Skip(e.FirstSample + e.SampleCount + 1));
            channel.Samples = finalSamples.ToArray();
        }

        var finalPreSamples = e.FirstSample > triggerSample
                                  ? session.PreTriggerSamples
                                  : session.PreTriggerSamples - e.SampleCount;

        var regions      = sampleViewer.Regions;
        var finalRegions = new List<SampleRegion>();

        foreach (var region in regions) {
            var minRegion = Math.Min(region.FirstSample, region.LastSample);
            var maxRegion = Math.Max(region.FirstSample, region.LastSample);

            if (minRegion >= e.FirstSample && maxRegion <= lastSample) //removed
                continue;

            if (maxRegion <= e.FirstSample && maxRegion <= lastSample) //Region before delete, do not modify
            {
                // do nothing
            }
            else if (minRegion >= e.FirstSample && minRegion >= lastSample) //Region after delete, offset n samples
            {
                region.FirstSample -= e.SampleCount;
                region.LastSample  -= e.SampleCount;
            }
            else if (minRegion >= e.FirstSample && maxRegion > lastSample) //Begin of region cropped
            {
                region.FirstSample = lastSample;
                region.LastSample  = maxRegion;

                if (region.LastSample - region.FirstSample < 1) //Regions smaller than 2 samples are removed
                    continue;

                region.FirstSample -= e.SampleCount;
                region.LastSample  -= e.SampleCount;
            }
            else if (minRegion < e.FirstSample && maxRegion <= lastSample) //End of region cropped
            {
                region.FirstSample = minRegion;
                region.LastSample  = e.FirstSample;

                if (region.LastSample - region.FirstSample < 1) //Regions smaller than 2 samples are removed
                    continue;
            }
            else //Deleted samples are inside region (not possible, just left for sanity)
            {
                region.LastSample -= e.SampleCount;

                if (region.LastSample - region.FirstSample < 1) //Regions smaller than 2 samples are removed
                    continue;
            }

            finalRegions.Add(region);
            continue;
        }

        UpdateSamples(e.FirstSample, nCount, finalPreSamples, finalRegions);
    }

    private void UpdateSamples(int firstSample, int totalSamples, int finalPreSamples, List<SampleRegion> finalRegions)
    {
        Debug.Assert(session != null, nameof(session) + " != null");
        session.PreTriggerSamples  = finalPreSamples;
        session.PostTriggerSamples = totalSamples - finalPreSamples;

        sampleViewer.BeginUpdate();
        sampleViewer.PreSamples = 0;
        sampleViewer.Bursts     = null;
        sampleViewer.EndUpdate();

        samplePreviewer.UpdateSamples(channelViewer.Channels, session.TotalSamples);
        samplePreviewer.ViewPosition = sampleViewer.FirstSample;

        clearRegions();

        if (finalRegions.Count > 0)
            addRegions(finalRegions);


        scrSamplePos.Maximum = totalSamples - 1;
        updateSamplesInDisplay(firstSample - 1, (int)tkInScreen.Value);
    }

    private void SampleMarker_UserMarkerSelected(object? sender, UserMarkerEventArgs e)
    {
        Debug.Assert(session != null, nameof(session) + " != null");
        if (e.Position > session.TotalSamples)
            return;

        updateUserMarkers(e.Position);
    }

    private async void SampleMarker_MeasureSamples(object? sender, SamplesEventArgs e)
    {
        try {
            Debug.Assert(session != null, nameof(session) + " != null");
            if (e.FirstSample + e.SampleCount > session.TotalSamples) {
                await this.ShowError("Out of range", "Selected range outside of the sample bounds.");
                return;
            }

            var names = channelViewer.Channels.Select(c => c.ChannelName).ToArray();

            for (var buc = 0; buc < names.Length; buc++)
                if (string.IsNullOrWhiteSpace(names[buc]))
                    names[buc] = (buc + 1).ToString();

            var dlg = new MeasureDialog();
            dlg.SetData(names,
                        session.CaptureChannels.Select(c => c.Samples != null
                                                                ? c.Samples.Skip(e.FirstSample).Take(e.SampleCount)
                                                                   .ToArray()
                                                                : []), session.Frequency);
            await dlg.ShowDialog(this);
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private async void MnuNetSettings_Click(object? sender, RoutedEventArgs e)
    {
        try {
            if (driver == null)
                return;

            var dlg = new NetworkSettingsDialog();
            if (!await dlg.ShowDialog<bool>(this)) return;

            var res = driver.SendNetworkConfig(dlg.AccessPoint, dlg.Password, dlg.Address, dlg.Port);
            if (!res)
                await this.ShowError("Error", "Error updating network settings, restart the device and try again.");
            else
                await this.ShowInfo("Updated", "Network settings updated successfully.");
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    #region Voltage setup control

    private async void mnuVoltSettings_Click(object? sender, RoutedEventArgs e)
    {
        try {
            await Console.Error.WriteLineAsync("mnuVoltSettings_Click");

#if(VOLT_DEBUG)
            if (driver == null)
                return;
            var v = driver.Voltages;
            var       b = driver.IsSetVoltSupported;
            if (b.Any(bb => !bb)) {
                return;
            }
#else
// TODO delete me --------
            List<List<uint>> v = [];
            List<bool>       b = [];

            if (driver == null) {
                driver = new EmulatedAnalyzerDriver(4);
                var supp = false;
                for (uint i = 0; i < 4; i++) {
                    var d = new List<uint>();
                    for (uint j = 0; j < 3; j++) d.Add(3300 + 100 * j);

                    v.Add(d);
                    b.Add(supp);
                    supp = !supp;
                }
            }
            else {
                v = driver.Voltages;
                b = driver.IsSetVoltSupported;
            }

#endif

            // setup dialog before display
            var dlg = new VoltageSetupDialog(v, b);

            var dlgRes = await dlg.ShowDialog<bool>(this);
            if (!dlgRes) return;
            var action = dlg.dlgActionResult == 1 ? VoltSetAction.ActionWithCapture : VoltSetAction.ActionUpdNow;

            var dlgOut = dlg.dlgOut;

            await Console.Error.WriteLineAsync($"VoltSetAction: {action}");

            try {
                switch (action) {
                    case VoltSetAction.ActionWithCapture:
                        // only update Voltages field(s) in devices
                        driver.Voltages = dlgOut;
                        await this.ShowInfo("Saved", "Input voltages will be set before capture starts.");
                        return;

                    case VoltSetAction.ActionUpdNow:
                        var res = driver.SetVoltages(dlgOut);
                        if (res == CaptureError.None)
                            await this.ShowInfo("Success", "Input voltages are set.");
                        else
                            await this.ShowError("Error",
                                                 "Error setting input voltages, restart the device and try again.");
                        return;

                    case VoltSetAction.ActionNone:
                    default:
                        throw new ArgumentOutOfRangeException {
                                                                  HelpLink = null,
                                                                  HResult  = 0,
                                                                  Source   = null
                                                              };
                }
            }
            catch
                (Exception ex) {
                await Console.Error.WriteLineAsync(ex.ToString());
                throw; // TODO handle exception
            }
        }
        catch (Exception ex1) {
            await Console.Error.WriteLineAsync(ex1.ToString());
            throw; // TODO handle exception
        }
    }

    #endregion

    private async void MnuExport_Click(object? sender, RoutedEventArgs e)
    {
        try {
            var sf = new SaveFileDialog();
            {
                sf.Filters.Add(new FileDialogFilter
                               { Name = "Comma-separated values file", Extensions = ["csv"] });

                var file = await sf.ShowAsync(this);

                if (string.IsNullOrWhiteSpace(file))
                    return;

                var sw = new StreamWriter(File.Create(file));

                var sb = new StringBuilder();

                for (var buc = 0; buc < channelViewer.Channels.Length; buc++) {
                    sb.Append(string.IsNullOrWhiteSpace(channelViewer.Channels[buc].ChannelName)
                                  ? $"Channel {buc + 1}"
                                  : channelViewer.Channels[buc].ChannelName);

                    if (buc < channelViewer.Channels.Length - 1)
                        sb.Append(',');
                }

                await sw.WriteLineAsync(sb.ToString());

                Debug.Assert(session != null, nameof(session) + " != null");
                for (var sample = 0; sample < session.TotalSamples; sample++) {
                    sb.Clear();

                    foreach (var t in session.CaptureChannels) {
                        Debug.Assert(t.Samples != null, "t.Samples != null");
                        sb.Append($"{t.Samples[sample]},");
                    }

                    sb.Remove(sb.Length - 1, 1);

                    await sw.WriteLineAsync(sb.ToString());
                }

                sw.Close();
                await sw.DisposeAsync();
            }
        }
        catch (Exception ex) {
            await this.ShowError("Unhandled exception", $"{ex.Message} - {ex.StackTrace}");
        }
    }

    private void MnuExit_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Driver_CaptureCompleted(object? sender, CaptureEventArgs e)
    {
        Dispatcher.UIThread.InvokeAsync(async () => {
            clearRegions();

            if (!e.Success)
                await this.ShowError("Error",
                                     "Error capturing samples, try again and if the error persist restart the application and the device.");

            updateChannels();

            Debug.Assert(session != null, nameof(session) + " != null");

            sampleViewer.Bursts = session.Bursts?.Select(b => b.BurstSampleStart).ToArray();
            sampleMarker.Bursts = session.Bursts;

            btnCapture.IsEnabled   = true;
            btnRepeat.IsEnabled    = true;
            btnOpenClose.IsEnabled = true;
            btnAbort.IsEnabled     = false;
            mnuSave.IsEnabled      = true;
            mnuExport.IsEnabled    = true;

            mnuSettings.IsEnabled = driver?.DriverType == AnalyzerDriverType.Serial &&
                                    (driver.DeviceVersion?.Contains("WIFI") ?? false);

            scrSamplePos.Maximum = session.TotalSamples - 1;
            updateSamplesInDisplay(session.PreTriggerSamples - 2, Math.Max(session.PreTriggerSamples - 10, 0));

            LoadInfo();
            GetPowerStatus();
        });
    }

    private static void ExtractSamples(AnalyzerChannel? channel, int ChannelIndex, UInt128[]? samples)
    {
        if (channel == null || samples == null)
            return;

        var mask = (UInt128)1 << ChannelIndex;
        channel.Samples = samples.Select(s => (s & mask) != 0 ? (byte)1 : (byte)0).ToArray();
    }

    private async void btnOpenClose_Click(object? sender, EventArgs e)
    {
        try {
            if (driver == null)
                // Open action
            {
                if (ddPorts.SelectedIndex == -1) {
                    await this.ShowError("Error", "Select a serial port to connect.");
                    return;
                }

                try {
                    if (ddPorts.SelectedItem is not PortItem port)
                        return;

                    driver = port.Port switch {
                                 "Autodetect"  => await BeginAutodetect(),
                                 "Network"     => await BeginNetwork(),
                                 "Multidevice" => await BeginMultidevice(),
                                 _             => await BeginSerial(port.Port)
                             };

                    if (driver != null) {
                        driver.CaptureCompleted += Driver_CaptureCompleted;
                        lblBootloader.IsVisible =  true;
                        lblInfo.IsVisible       =  true;
                    }
                }
                catch (Exception ex) {
                    await this.ShowError("Error", $"Cannot connect to device: ({ex.Message}).");
                    return;
                }

                if (driver != null) // the hardware device was opened
                {
                    lblConnectedDevice.Text = driver.DeviceVersion;
                    ddPorts.IsEnabled       = false;
                    btnRefresh.IsEnabled    = false;
                    btnOpenClose.Content    = "Close device";
                    btnCapture.IsEnabled    = true;
                    btnRepeat.IsEnabled     = true;
                    mnuSettings.IsEnabled = driver.DriverType == AnalyzerDriverType.Serial &&
                                            (driver.DeviceVersion?.Contains("WIFI") ?? false);
                    tmrPower.Change(30000, Timeout.Infinite);
                    driver.CaptureCompleted   += Driver_CaptureCompleted;
                    mnuVoltSettings.IsEnabled =  true;
                }
            }
            else {
                // Close action
                driver.Dispose();
                driver                  = null;
                lblConnectedDevice.Text = "< None >";
                ddPorts.IsEnabled       = true;
                btnRefresh.IsEnabled    = true;
                btnOpenClose.Content    = "Open device";
                RefreshPorts();
                btnCapture.IsEnabled  = false;
                btnRepeat.IsEnabled   = false;
                mnuSettings.IsEnabled = false;
                tmrPower.Change(Timeout.Infinite, Timeout.Infinite);
                lblBootloader.IsVisible   = true;
                lblInfo.IsVisible         = true;
                currentKnownDevice        = null;
                mnuVoltSettings.IsEnabled = false;
            }

            GetPowerStatus();
        }
        catch (Exception ex) {
            await Console.Error.WriteLineAsync(ex.ToString());
            throw; // TODO handle exception
        }
    }

    private async Task<AnalyzerDriverBase?> BeginSerial(string port)
    {
        try {
            return new LogicAnalyzerDriver(port);
        }
        catch (Exception ex) {
            await this.ShowError("Error", $"Cannot connect to device: ({ex.Message}).");
            return null;
        }
    }

    private async Task<AnalyzerDriverBase?> BeginMultidevice()
    {
        try {
            var dlg = new MultiConnectDialog();

            if (!await dlg.ShowDialog<bool>(this) || dlg.ConnectionStrings == null)
                return null;

            return new MultiAnalyzerDriver(dlg.ConnectionStrings);
        }
        catch (Exception ex) {
            await this.ShowError("Error", $"Cannot connect to device: ({ex.Message}).");
            return null;
        }
    }

    private async Task<AnalyzerDriverBase?> BeginNetwork()
    {
        try {
            var dlg = new NetworkDialog();
            if (!await dlg.ShowDialog<bool>(this))
                return null;

            return new LogicAnalyzerDriver(dlg.Address + ":" + dlg.Port);
        }
        catch (Exception ex) {
            await this.ShowError("Error", $"Cannot connect to device: ({ex.Message}).");
            return null;
        }
    }

    private async Task<AnalyzerDriverBase?> BeginAutodetect()
    {
        var detected = DeviceDetector.Detect();

        switch (detected.Length) {
            case 0:
                await this.ShowError("Error", "No devices detected.");
                return null;

            case > 0: {
                if (detected.Length == 1) {
                    return new LogicAnalyzerDriver(detected[0].PortName);
                }
                else {
                    var knownDevice = GetKnownDevice(detected);

                    if (knownDevice != null) {
                        currentKnownDevice  = knownDevice;
                        lblForget.IsVisible = true;
                        return new MultiAnalyzerDriver(detected
                                                       .OrderBy(d => knownDevice.Entries
                                                                    .First(e => e.SerialNumber == d.SerialNumber).Order)
                                                       .Select(d => d.PortName)
                                                       .ToArray());
                    }
                    else {
                        if (await this.ShowConfirm("Multiple devices",
                                                   "A new set of analyzers has been detected, do you want to register them as a multianalizer?")) {
                            var dlg = new MultiComposeDialog {
                                                                 Devices = detected
                                                             };
                            var result = await dlg.ShowDialog<bool?>(this);

                            if (result == true && dlg.ComposedDevice != null) {
                                var cdev = dlg.ComposedDevice;
                                StoreKnownDevice(cdev);
                                currentKnownDevice  = cdev;
                                lblForget.IsVisible = true;
                                return new MultiAnalyzerDriver(detected
                                                               .OrderBy(d => dlg.ComposedDevice.Entries
                                                                            .First(e => e.SerialNumber ==
                                                                                d.SerialNumber).Order)
                                                               .Select(d => d.PortName)
                                                               .ToArray());
                            }
                            else {
                                return null;
                            }
                        }
                        else {
                            return null;
                        }
                    }
                }
            }
            default:
                await this.ShowInfo("No device", "No devices detected, try to select the device manually.");
                return null;
        }
    }

    private void StoreKnownDevice(KnownDevice cdev)
    {
        knownDevices.Add(cdev);
        AppSettingsManager.PersistSettings("knownDevices.json", knownDevices);
    }

    private KnownDevice? GetKnownDevice(DetectedDevice[] detected)
    {
        var device = knownDevices.FirstOrDefault(d => d.Entries.Length == detected.Length &&
                                                      d.Entries.All(e =>
                                                                        detected.Any(dd => dd.SerialNumber ==
                                                                            e.SerialNumber)));

        return device;
    }

    private void GetPowerStatus()
    {
        if (driver is not { IsNetwork: true }) {
            pnlPower.IsVisible = false;
            return;
        }

        if (driver.IsCapturing)
            return;

        var powerStatus = driver.GetVoltageStatus();

        if (string.IsNullOrWhiteSpace(powerStatus) || powerStatus == "UNSUPPORTED") {
            pnlPower.IsVisible = false;
            return;
        }

        var parts = powerStatus.Split("_");

        if (parts.Length != 2) return;
        lblVoltage.Text = parts[0];

        using var str = AssetLoader.Open(new Uri(parts[1] == "1"
                                                     ? "avares://LogicAnalyzer/Assets/plug.png"
                                                     : "avares://LogicAnalyzer/Assets/battery.png"));
        var bmp    = new Bitmap(str);
        var oldSrc = imgPowerSource.Source;
        imgPowerSource.Source = bmp;
        pnlPower.IsVisible    = true;
        if (oldSrc is IDisposable disposable)
            disposable.Dispose();
    }

    private void btnRefresh_Click(object? sender, RoutedEventArgs e)
    {
        RefreshPorts();
    }

    private void RefreshPorts()
    {
        var devices = DeviceDetector.Detect();
        var ports   = SerialPort.GetPortNames().ToList();

        var portItems = new List<PortItem>();

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            portItems.Add(new PortItem { Port = "Autodetect", Icon = "" });

        foreach (var port in ports) {
            var device = devices.FirstOrDefault(d => d.PortName.ToLower() == port.ToLower());

            if (device != null)
                portItems.Add(new PortItem { Port = port, SerialNumber = device.SerialNumber, Icon = "" });
            else
                portItems.Add(new PortItem { Port = port, Icon = "" });
        }

        portItems.Add(new PortItem { Port = "Network", Icon     = "" });
        portItems.Add(new PortItem { Port = "Multidevice", Icon = "" });

        ddPorts.ItemsSource = null;
        ddPorts.ItemsSource = portItems.ToArray();
    }

    private async void btnRepeat_Click(object? sender, RoutedEventArgs e)
    {
        if (session == null) {
            await this.ShowError("Error", "No capture to repeat");
            return;
        }

        //preserveSamples = true;
        await BeginCapture();
    }

    private async void btnCapture_Click(object? sender, RoutedEventArgs e)
    {
        if (driver == null)
            return;

        var dialog = new CaptureDialog();

        dialog.Initialize(driver);

        if (!await dialog.ShowDialog<bool>(this))
            return;

        session = dialog.SelectedSettings;
        //preserveSamples = false;

        tmrPower.Change(Timeout.Infinite, Timeout.Infinite);

        try {
            if (!await BeginCapture())
                return;

            var settingsFile = $"cpSettings{driver.DriverType}.json";
            var settings     = session.Clone();

            foreach (var channel in settings.CaptureChannels)
                channel.Samples = null;

            AppSettingsManager.PersistSettings(settingsFile, settings);
        }
        finally {
            tmrPower.Change(30000, Timeout.Infinite);
        }
    }

    private void btnAbort_Click(object? sender, RoutedEventArgs e)
    {
        driver?.StopCapture();
        btnCapture.IsEnabled   = true;
        btnRepeat.IsEnabled    = true;
        btnOpenClose.IsEnabled = true;
        btnAbort.IsEnabled     = false;
    }

    private async Task<bool> BeginCapture()
    {
        if (driver == null) return false;
        if (session == null) return false;

        var error = driver.StartCapture(session);
        if (error != CaptureError.None) {
            await ShowError(error);
            return false;
        }

        btnCapture.IsEnabled   = false;
        btnRepeat.IsEnabled    = false;
        btnOpenClose.IsEnabled = false;
        btnAbort.IsEnabled     = true;
        mnuSettings.IsEnabled  = false;
        return true;
    }

    private async Task ShowError(CaptureError error)
    {
        switch (error) {
            case CaptureError.Busy:
                await this.ShowError("Error", "Device is busy, stop the capture before starting a new one.");
                return;
            case CaptureError.BadParams:
                await this.ShowError("Error",
                                     "Specified parameters are incorrect. Check the documentation in the repository to validate them.");
                return;
            case CaptureError.HardwareError:
                await this.ShowError("Error",
                                     "Device reported error starting capture. Restart the device and try again.");
                return;
            case CaptureError.UnexpectedError:
                await this.ShowError("Error",
                                     "Unexpected error, restart the application and the device and try again.");
                return;
            case CaptureError.None:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(error), error, null);
        }
    }

    private void ScrSamplePos_PointerLeave(object? sender, PointerEventArgs e)
    {
        tmrHideSamples.Change(2000, Timeout.Infinite);
    }

    private void ScrSamplePos_PointerEnter(object? sender, PointerEventArgs e)
    {
        tmrHideSamples.Change(Timeout.Infinite, Timeout.Infinite);
        samplePreviewer.IsVisible = true;
    }

    private void scrSamplePos_ValueChanged(object? sender, ScrollEventArgs e)
    {
        updateSampleDisplays();
    }

    private void tkInScreen_ValueChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        updateSampleDisplays();
    }

    private void btnJmpTrigger_Click(object? sender, RoutedEventArgs e)
    {
        if (session?.CaptureChannels != null && session != null)
            updateSamplesInDisplay((int)Math.Max(session.PreTriggerSamples - tkInScreen.Value / 10, 0),
                                   (int)tkInScreen.Value);
    }

    private async void mnuSave_Click(object? sender, RoutedEventArgs e)
    {
        try {
            var sf = new SaveFileDialog();
            {
                sf.Filters.Add(new FileDialogFilter
                               { Name = "Logic analyzer captures", Extensions = ["lac"] });
                var file = await sf.ShowAsync(this);

                if (string.IsNullOrWhiteSpace(file))
                    return;

                if (session == null) throw new NullReferenceException();

                var sets = session.Clone();
                sets.PreTriggerSamples = sampleViewer.PreSamples;
                sets.LoopCount         = sampleViewer.Bursts?.Length ?? 0;

                var ex = new ExportedCapture { Settings = sets, SelectedRegions = sampleViewer.Regions };

                await File.WriteAllTextAsync(file,
                                             JsonConvert.SerializeObject(ex, new JsonConverter[] {
                                                                                 new SampleRegion.
                                                                                     SampleRegionConverter()
                                                                             }));
            }
        }
        catch (Exception ex) {
            await this.ShowError("Unhandled exception", $"{ex.Message} - {ex.StackTrace}");
        }
    }

    private async void mnuOpen_Click(object? sender, RoutedEventArgs e)
    {
        try {
            var sf = new OpenFileDialog();
            {
                sf.Filters.Add(new FileDialogFilter
                               { Name = "Logic analyzer captures", Extensions = ["lac"] });

                var file = (await sf.ShowAsync(this))?.FirstOrDefault();

                if (string.IsNullOrWhiteSpace(file))
                    return;

                ExportedCapture? ex = null;
                try {
                    ex = JsonConvert.DeserializeObject<ExportedCapture>(await File.ReadAllTextAsync(file),
                                                                        new JsonConverter[]
                                                                        { new SampleRegion.SampleRegionConverter() });
                }
                catch (Exception exeption) {
                    Console.WriteLine(exeption.Message);
                }

                if (ex == null)
                    return;

                session = ex.Settings;

                if (ex.Samples != null)
                    for (var buc = 0; buc < session.CaptureChannels.Length; buc++)
                        ExtractSamples(session.CaptureChannels[buc], buc, ex.Samples);

                updateChannels();

                mnuSave.IsEnabled   = true;
                mnuExport.IsEnabled = true;

                driver = new EmulatedAnalyzerDriver(5);

                clearRegions();

                if (ex.SelectedRegions != null)
                    addRegions(ex.SelectedRegions);

                scrSamplePos.Maximum = session.TotalSamples - 1;

                updateSamplesInDisplay(Math.Max(session.PreTriggerSamples - 10, 0),
                                       Math.Min(100, session.TotalSamples / 10));

                LoadInfo();
            }
        }
        catch (Exception ex) {
            await this.ShowError("Unhandled exception", $"{ex.Message} - {ex.StackTrace}");
        }
    }

    private void LoadInfo()
    {
        if (session == null) return;
        var triggerType = session.TriggerType.ToString();

        lblFreq.Text        = $"{session.Frequency:n0}" + " Hz";
        lblPreSamples.Text  = $"{session.PreTriggerSamples:n0}";
        lblPostSamples.Text = $"{session.PostTriggerSamples:n0}";
        lblSamples.Text     = $"{session.TotalSamples:n0}";
        lblChannels.Text    = session.CaptureChannels.Length.ToString();
        lblTrigger.Text     = $"{triggerType}, channel {session.TriggerChannel + 1}";

        lblValue.Text = session.TriggerType == 0
                            ? session.TriggerInverted ? "Negative" : "Positive"
                            : GenerateStringTrigger(session.TriggerPattern, session.TriggerBitCount);
    }

    private static string GenerateStringTrigger(ushort triggerPattern, int bitCount)
    {
        var value = "";
        for (var buc = 0; buc < bitCount; buc++)
            value += (triggerPattern & (1 << buc)) == 0 ? "0" : "1";
        return value;
    }

    private void sampleMarker_RegionCreated(object? sender, RegionEventArgs e)
    {
        if (e.Region == null)
            return;

        addRegion(e.Region);
    }

    private void sampleMarker_RegionDeleted(object? sender, RegionEventArgs e)
    {
        if (e.Region == null)
            return;

        removeRegion(e.Region);
    }

    private void updateUserMarkers(int? userPosition)
    {
        foreach (var display in markerDisplays)
            display.SetUserMarker(userPosition);
    }

    private void addRegions(IEnumerable<SampleRegion> regions)
    {
        foreach (var display in regionDisplays)
            display.AddRegions(regions);
    }

    private void clearRegions()
    {
        foreach (var display in regionDisplays)
            display.ClearRegions();
    }

    private void addRegion(SampleRegion region)
    {
        foreach (var display in regionDisplays)
            display.AddRegion(region);
    }

    private void removeRegion(SampleRegion region)
    {
        foreach (var display in regionDisplays)
            display.RemoveRegion(region);
    }

    private void updateSamplesInDisplay(int FirstSample, int VisibleSamples)
    {
        scrSamplePos.Value = FirstSample;
        tkInScreen.Value   = VisibleSamples;
        updateSampleDisplays();
    }

    private void updateSampleDisplays()
    {
        foreach (var display in sampleDisplays)
            display.UpdateVisibleSamples((int)scrSamplePos.Value, (int)tkInScreen.Value);
    }

    private void updateChannels()
    {
        sampleViewer.BeginUpdate();
        if (session != null) {
            sampleViewer.PreSamples = session.PreTriggerSamples;
            sampleViewer.SetChannels(session.CaptureChannels, session.Frequency);
            sampleViewer.EndUpdate();

            samplePreviewer.UpdateSamples(session.CaptureChannels, session.TotalSamples);
            samplePreviewer.ViewPosition = sampleViewer.FirstSample;

            channelViewer.Channels = session.CaptureChannels;

            sgManager.SetChannels(session.Frequency, session.CaptureChannels);
        }
    }

    private class PortItem
    {
        public          string? Icon         { get; set; }
        public required string  Port         { get; set; }
        public          string? SerialNumber { get; set; }
    }
}