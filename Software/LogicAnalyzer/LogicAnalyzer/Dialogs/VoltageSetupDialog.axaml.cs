using Avalonia.Controls;
using LogicAnalyzer.Extensions;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;

namespace LogicAnalyzer.Dialogs;

public partial class VoltageSetupDialog : Window
{
    public int dlgActionResult = 0; // do nothing

    private static readonly ObservableCollection<string> ComboSelectionList =
        ["0.0", "1.8", "2.5", "3.3", "5.0", "Custom"];

    private static readonly List<double> CombosVoltages = ComboSelectionList
                                                          .Select(s => s == "Custom"
                                                                           ? -1.0
                                                                           : double.Parse(s, CultureInfo
                                                                                    .InvariantCulture))
                                                          .ToList();

    private readonly List<List<Tuple<ComboBox, TextBox>>> combos = [];
    public readonly  List<List<uint>>                     dlgOut;
    private readonly List<bool>                           devSupported;

    private IBrush? defBrush;
    private Thickness defThickness;

    private readonly int N_GROUPS = 4;

    private Grid CreateDynamicGrid(int rowCount)
    {
        // 1. Initialize the Grid
        var myGrid = new Grid {
                                  Margin = new Thickness(10, 15, 10, 15)
                              };

        var    totalRows  = rowCount + 2;
        string starsDefinition = "100, " + string.Join(", ", Enumerable.Repeat("*", N_GROUPS));
        myGrid.ColumnDefinitions = ColumnDefinitions.Parse(starsDefinition);
        for (var i = 0; i < totalRows; i++) myGrid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));

        var label1 = new TextBlock {
                                       Text   = "Inputs 1 .. 8",
                                       Margin = new Thickness(5, 0, 5, 5)
                                   };
        Grid.SetRow(label1, 0);
        Grid.SetColumn(label1, 1);
        label1.HorizontalAlignment = HorizontalAlignment.Center;
        label1.VerticalAlignment   = VerticalAlignment.Center;
        myGrid.Children.Add(label1);


        var label2 = new TextBlock {
                                       Text   = "Inputs 9 .. 16",
                                       Margin = new Thickness(5, 0, 5, 5)
                                   };
        Grid.SetRow(label2, 0);
        Grid.SetColumn(label2, 2);
        label2.HorizontalAlignment = HorizontalAlignment.Center;
        label2.VerticalAlignment   = VerticalAlignment.Center;
        myGrid.Children.Add(label2);


        var label3 = new TextBlock {
                                       Text   = "Inputs 17 .. 24",
                                       Margin = new Thickness(5, 0, 5, 5)
                                   };
        Grid.SetRow(label3, 0);
        Grid.SetColumn(label3, 3);
        label3.HorizontalAlignment = HorizontalAlignment.Center;
        label3.VerticalAlignment   = VerticalAlignment.Center;
        myGrid.Children.Add(label3);

        for (var i = 1; i <= rowCount; i++) {
            var labelD = new TextBlock { Text = $"Device {i}" };
            Grid.SetRow(labelD, i);
            Grid.SetColumn(labelD, 0);
            labelD.HorizontalAlignment = HorizontalAlignment.Center;
            labelD.VerticalAlignment   = VerticalAlignment.Center;
            myGrid.Children.Add(labelD);
        }

        var btnUpload = new Button {
                                       Content             = "Upload",
                                       HorizontalAlignment = HorizontalAlignment.Right,
                                       VerticalAlignment   = VerticalAlignment.Bottom,
                                       Margin              = new Thickness(10, 10, 0, 10)
                                   };
        Grid.SetRow(btnUpload, totalRows - 1);
        Grid.SetColumn(btnUpload, 2);
        ToolTip.SetTip(btnUpload, "Save input voltages and upload onto device(s) now");
        myGrid.Children.Add(btnUpload);

        var btnSave = new Button {
                                     Content             = "Save",
                                     HorizontalAlignment = HorizontalAlignment.Left,
                                     VerticalAlignment   = VerticalAlignment.Bottom,
                                     Margin              = new Thickness(10, 10, 0, 10)
                                 };
        Grid.SetRow(btnSave, totalRows - 1);
        Grid.SetColumn(btnSave, 3);
        ToolTip.SetTip(btnSave, "Save input voltages to be uploaded onto device(s) with the capture start");
        myGrid.Children.Add(btnSave);

        var btnCancel = new Button {
                                       Content             = "Cancel",
                                       HorizontalAlignment = HorizontalAlignment.Center,
                                       VerticalAlignment   = VerticalAlignment.Bottom,
                                       Margin              = new Thickness(15, 10, 10, 10)
                                   };
        Grid.SetRow(btnCancel, totalRows - 1);
        Grid.SetColumn(btnCancel, 3);
        ToolTip.SetTip(btnCancel, "Discard changes and close the window");
        myGrid.Children.Add(btnCancel);

        // Optional: Add some visual helper like ShowGridLines (for debugging)
        // myGrid.ShowGridLines = true;

        btnSave.Click   += BtnSave_Click;
        btnUpload.Click += BtnUpload_Click;
        btnCancel.Click += BtnCancel_Click;
        var cBoxWidth = "Custom".Length * 9 + 40;
        for (var dev = 0; dev < rowCount; dev++) {
            var grp = new List<Tuple<ComboBox, TextBox>>();
            for (var inputsGroup = 0; inputsGroup < N_GROUPS; inputsGroup++) {

                var cellContainer = new Grid
                                    {
                                        Margin = new Thickness(5) // Outer padding for the cell
                                    };
                cellContainer.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Parse("*"))); // Col 0
                cellContainer.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Parse("*"))); // Col 1
                cellContainer.ColumnDefinitions[0].MaxWidth = double.PositiveInfinity;

                var comboBox = new ComboBox {
                                                HorizontalAlignment = HorizontalAlignment.Stretch,
                                                VerticalAlignment   = VerticalAlignment.Center,
                                                ItemsSource         = ComboSelectionList,
                                                SelectedIndex       = 0,
                                                Margin              = new Thickness(10, 10, 5, 10),
                                                Width               = cBoxWidth
                                            };
                comboBox.SelectionChanged += OnAnySelectionChanged;

                var textBox = new TextBox {
                                              HorizontalAlignment = HorizontalAlignment.Stretch,
                                              VerticalAlignment   = VerticalAlignment.Center,
                                              MaxLength           = 4,
                                              IsEnabled           = false,
                                              Margin              = new Thickness(0, 10, 15, 10)
                                          };

                defBrush     = textBox.BorderBrush;
                defThickness = textBox.BorderThickness;

                Grid.SetColumn(comboBox, 0);
                Grid.SetColumn(textBox, 1);
                cellContainer.Children.Add(comboBox);
                cellContainer.Children.Add(textBox);

                Grid.SetRow(cellContainer, dev + 1);
                Grid.SetColumn(cellContainer, inputsGroup + 1);
                myGrid.Children.Add(cellContainer);
                grp.Add(new Tuple<ComboBox, TextBox>(comboBox, textBox));
            }

            combos.Add(grp);
        }
        return myGrid;
    }

    public VoltageSetupDialog(List<List<uint>> v, List<bool> b)
    {
        if (v.Count != b.Count) throw new ArgumentException("VoltageSetupDialog() arguments error!");
        var nRows       = v.Count;
        var dynamicGrid = CreateDynamicGrid(nRows);
        SizeToContent = SizeToContent.WidthAndHeight;
        Content       = dynamicGrid;
        devSupported          = b;
        UpdateFromDevice(v);
        dlgOut = v.Select(inner => new List<uint>(new uint[inner.Count])).ToList();
        InitializeComponent();
    }

    // Updates combo boxes' values
    private void UpdateFromDevice(List<List<uint>> v)
    {
        for (var i = 0; i < v.Count; i++) {
            var d           = v.ElementAt(i);
            var rowDisabled = !devSupported[i];
            for (var j = 0; j < d.Count; j++) {
                var cell = combos.ElementAt(i).ElementAt(j); //cell
                if (rowDisabled) {
                    cell.Item1.IsEnabled     = false;
                    cell.Item1.SelectedIndex = -1;
                    cell.Item2.IsEnabled     = false;
                    cell.Item2.Clear();
                }
                else {
                    var volts  = d.ElementAt(j); // incoming volts
                    var dVolts = Math.Round((double)volts / 1000, 2);
                    var index = CombosVoltages.IndexOf(dVolts);
                    if (index != -1) {
                        cell.Item1.SelectedIndex = index;
                        cell.Item2.IsEnabled     = false;
                        cell.Item2.Clear();
                    }
                    else {
                        cell.Item1.SelectedIndex = ComboSelectionList.Count - 1;
                        cell.Item2.IsEnabled     = true;
                        cell.Item2.Text          = dVolts.ToString("F2");
                    }
                }
            }
        }
    }

    // Validates user input on exit
    private bool ValidateInputs()
    {
        var                retVal = true;
        const NumberStyles style  = NumberStyles.AllowDecimalPoint;

        // reset previous redness
        foreach (var cell in combos.SelectMany(innerList => innerList)) {
            if (defBrush is not null) cell.Item2.BorderBrush     = defBrush;
            cell.Item2.BorderThickness = defThickness;
        }

        for (var i = 0; i < combos.Count; i++) {
            var row         = combos.ElementAt(i);
            var rowDisabled = !devSupported[i];
            if (rowDisabled) continue;
            for (var j = 0; j < row.Count; j++) {
                var cell = combos.ElementAt(i).ElementAt(j); //cell
                if (cell.Item1.SelectedIndex == ComboSelectionList.Count - 1) {
                    // custom
                    if (double.TryParse(cell.Item2.Text, style, CultureInfo.InvariantCulture, out var val)) {
                        var dval = Math.Round(val * 1000, 0);
                        if (dval is <= 5200 and > 0) {
                            dlgOut[i][j] = (uint)dval;
                        }
                        else {
                            // negative number or too big ?
                            retVal                     = false;
                            cell.Item2.BorderBrush     = Brushes.Red;
                            cell.Item2.BorderThickness = new Thickness(2);
                            Console.Error.WriteLine($"Not in range: {cell.Item2.Text} -> {val}");
                        }
                    }
                    else {
                        // not a number ?
                        retVal                     = false;
                        cell.Item2.BorderBrush     = Brushes.Red;
                        cell.Item2.BorderThickness = new Thickness(2);
                        Console.Error.WriteLine($"Can't parse {cell.Item2.Text}");
                    }
                }
                else {
                    // standard
                    dlgOut[i][j] = (uint)Math.Round(CombosVoltages.ElementAt(cell.Item1.SelectedIndex) * 1000, 0);
                }
            }
        }

        return retVal;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        this.FixStartupPosition();
    }

    private void BtnCancel_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        dlgActionResult = 0;
        Close(false);
    }

    private void BtnSave_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ValidateInputs()) {
            dlgActionResult = 1; // upload later
            Close(true);
        }
        else {
            Console.Error.WriteLine("Errors in the input!");
        }
    }

    private void BtnUpload_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ValidateInputs()) {
            dlgActionResult = 2; // upload now
            Close(true);
        }
        else {
            Console.Error.WriteLine("Errors in the input!");
        }
    }

    // Any combo box selection change goes here
    private void OnAnySelectionChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not ComboBox comboBox) return;
        foreach (var c in combos.SelectMany(item => item))
            c.Item2.IsEnabled = c.Item1.SelectedIndex == ComboSelectionList.Count - 1;
    }
}