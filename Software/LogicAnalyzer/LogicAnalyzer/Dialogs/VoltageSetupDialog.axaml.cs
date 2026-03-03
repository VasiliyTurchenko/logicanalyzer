using Avalonia.Controls;
using LogicAnalyzer.Extensions;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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

    private static readonly ObservableCollection<String> ComboSelectionList = ["0.0", "1.8", "2.5", "3.3", "5.0", "Custom"];
    private                 List<List<Tuple<ComboBox, TextBox>>>         combos             = [];

    private Grid CreateDynamicGrid(int rowCount)
    {
        // 1. Initialize the Grid
        var myGrid = new Grid {
                                  Margin = new Thickness(10, 15, 10, 15)
                              };

        // var bezel = new Border {
        //                            Background      = Brushes.LightGray,
        //                            BorderThickness = new Thickness(2)
        //                        };
        //
        // Grid.SetRow(bezel, 0);
        // Grid.SetColumn(bezel, 0);
        // Grid.SetRowSpan(bezel, 1);    // Span 2 rows
        // Grid.SetColumnSpan(bezel, 4); // Span 3 columns

   //     myGrid.Children.Add(bezel);

        var totalRows = rowCount + 2;
        myGrid.ColumnDefinitions = ColumnDefinitions.Parse("100, *, *, *");
        for (var i = 0; i < totalRows; i++) {
            myGrid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
        }

        var label1 = new TextBlock { Text = "Inputs 1 .. 8" };
        Grid.SetRow(label1, 0);
        Grid.SetColumn(label1, 1);
        label1.HorizontalAlignment = HorizontalAlignment.Center;
        label1.VerticalAlignment   = VerticalAlignment.Center;
        myGrid.Children.Add(label1);


        var label2 = new TextBlock { Text = "Inputs 9 .. 16" };
        Grid.SetRow(label2, 0);
        Grid.SetColumn(label2, 2);
        label2.HorizontalAlignment = HorizontalAlignment.Center;
        label2.VerticalAlignment   = VerticalAlignment.Center;
        myGrid.Children.Add(label2);


        var label3 = new TextBlock { Text = "Inputs 17 .. 24" };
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

        var btnCancel = new Button {
                                       Content             = "Cancel",
                                       HorizontalAlignment = HorizontalAlignment.Center,
                                       VerticalAlignment   = VerticalAlignment.Bottom,
                                       Margin              = new Thickness(10, 10, 10, 10)
                                   };
        Grid.SetRow(btnCancel, totalRows - 1);
        Grid.SetColumn(btnCancel, 3);
        ToolTip.SetTip(btnCancel, "Discard changes and close the window");
        myGrid.Children.Add(btnCancel);

        var btnSave = new Button {
                                     Content             = "Save",
                                     HorizontalAlignment = HorizontalAlignment.Center,
                                     VerticalAlignment   = VerticalAlignment.Bottom,
                                     Margin              = new Thickness(10, 10, 10, 10)
                                 };
        Grid.SetRow(btnSave, totalRows - 1);
        Grid.SetColumn(btnSave, 2);
        ToolTip.SetTip(btnSave, "Save input voltages to be uploaded onto device(s) with the capture start");
        myGrid.Children.Add(btnSave);


        var btnUpload = new Button {
                                       Content             = "Upload",
                                       HorizontalAlignment = HorizontalAlignment.Center,
                                       VerticalAlignment   = VerticalAlignment.Bottom,
                                       Margin              = new Thickness(10, 10, 10, 10)
                                   };
        Grid.SetRow(btnUpload, totalRows - 1);
        Grid.SetColumn(btnUpload, 1);
        ToolTip.SetTip(btnUpload, "Save input voltages and upload onto device(s) now");
        myGrid.Children.Add(btnUpload);

        // Optional: Add some visual helper like ShowGridLines (for debugging)
        myGrid.ShowGridLines = true;

        btnSave.Click   += BtnSave_Click;
        btnUpload.Click += BtnUpload_Click;
        btnCancel.Click += BtnCancel_Click;

        for (var dev = 0; dev < rowCount; dev++) {
            var grp = new List<Tuple<ComboBox, TextBox>>();
            for (var inputsGroup = 0; inputsGroup < 3; inputsGroup++) {
                var comboBox = new ComboBox {
                                                HorizontalAlignment = HorizontalAlignment.Left,
                                                VerticalAlignment   = VerticalAlignment.Center,
                                                ItemsSource         = ComboSelectionList,
                                                SelectedIndex = 0,
                                                Margin              = new Thickness(10, 10, 10, 10)
                                            };
                Grid.SetRow(comboBox, dev + 1);
                Grid.SetColumn(comboBox, inputsGroup + 1);
                myGrid.Children.Add(comboBox);
                comboBox.SelectionChanged += OnAnySelectionChanged;

                var textBox = new TextBox {
                                              HorizontalAlignment = HorizontalAlignment.Right,
                                              VerticalAlignment   = VerticalAlignment.Center,
                                              MaxLength           = 4,
                                              IsEnabled = false,
                                              Margin              = new Thickness(10, 10, 10, 10)
                                          };
                Grid.SetRow(textBox, dev + 1);
                Grid.SetColumn(textBox, inputsGroup + 1);
                myGrid.Children.Add(textBox);
                grp.Add(new Tuple<ComboBox, TextBox>(comboBox,textBox));
            }
            combos.Add(grp);
        }
        return myGrid;
    }

    public VoltageSetupDialog( /*List<List<uint>> v*/ int v)
    {
        //var nRows = v.Count;
        var nRows       = v;
        var dynamicGrid = CreateDynamicGrid(nRows);
        SizeToContent = SizeToContent.Height;
        Content       = dynamicGrid;

        InitializeComponent();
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
        dlgActionResult = 1; // upload later
        Close(true);
    }

    private void BtnUpload_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        dlgActionResult = 2; // upload now
        Close(true);
    }

    // Any combo box selection change goes here
    private void OnAnySelectionChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not ComboBox comboBox) return;
        foreach (var c in combos.SelectMany(item => item)) {
            c.Item2.IsEnabled = c.Item1.SelectedIndex == ComboSelectionList.Count - 1;
        }
    }

}