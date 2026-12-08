using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TimeTracker.Controller;
using TimeTracker.Models;
using TimeTracker.ViewModels;

namespace TimeTracker.Views;

public partial class MainWindow : Window
{
    private WindowPlacementStore? _placementStore;

    // Placement of the normal state, kept while the window is maximized
    private PixelPoint _normalPosition;
    private Size _normalSize;

    public MainWindow()
    {
        InitializeComponent();
    }

    internal MainWindowViewModel ViewModel { get; init; } = null!;

    /// <summary>
    ///     Restores the placement stored for the current monitor setup and stores it again when the window closes. To be
    ///     called before the window is shown.
    /// </summary>
    internal void UsePlacementStore(WindowPlacementStore store)
    {
        _placementStore = store;

        var placement = store.Get(GetScreens());
        if (placement is not null)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(placement.X, placement.Y);
            Width = placement.Width;
            Height = placement.Height;
            if (placement.IsMaximized) WindowState = WindowState.Maximized;
        }

        _normalPosition = Position;
        _normalSize = new Size(Width, Height);

        PositionChanged += (_, args) =>
        {
            if (WindowState == WindowState.Normal) _normalPosition = args.Point;
        };
        Resized += (_, args) =>
        {
            if (WindowState == WindowState.Normal) _normalSize = args.ClientSize;
        };
        Closing += (_, _) => SavePlacement();
    }

    private void SavePlacement()
    {
        if (_placementStore is null || WindowState == WindowState.Minimized) return;

        try
        {
            var isMaximized = WindowState is WindowState.Maximized or WindowState.FullScreen;
            var position = isMaximized ? _normalPosition : Position;
            var size = isMaximized ? _normalSize : ClientSize;
            _placementStore.Set(GetScreens(), new WindowPlacement(position.X, position.Y, size.Width, size.Height, isMaximized));
            _placementStore.Save();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A lost placement must not stop the app from closing
        }
    }

    private List<ScreenInfo> GetScreens()
    {
        return Screens.All
            .Select(_ => new ScreenInfo(_.Bounds.X, _.Bounds.Y, _.Bounds.Width, _.Bounds.Height,
                _.WorkingArea.X, _.WorkingArea.Y, _.WorkingArea.Width, _.WorkingArea.Height, _.Scaling, _.IsPrimary))
            .ToList();
    }

    private async void OnBrowseButtonClick(object? sender, RoutedEventArgs e)
    {
        var storageProvider = StorageProvider;

        // Create an OpenFilePickerOptions instance
        var options = new FilePickerOpenOptions
        {
            AllowMultiple = false,
            Title = "Select Data File"
        };

        var result = await storageProvider.OpenFilePickerAsync(options);
        if (result.Count == 0) return;

        // Errors are shown by the view model
        ViewModel.LoadDataFile(new FileInfo(result[0].Path.LocalPath));
    }

    private async void OnEditRecord(object? sender, RoutedEventArgs e)
    {
        var selected = ViewModel.SelectedRecord;
        await ShowEditRecord(true, selected);
    }

    private async void OnNewRecord(object? sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        var last = ViewModel.RawData.FirstOrDefault();
        var lastTime = last?.End ?? TimeOnly.FromDateTime(now);
        var newRecord = new TimeRecord
        {
            Date = DateOnly.FromDateTime(now),
            Start = lastTime,
            End = lastTime
        };

        await ShowEditRecord(false, newRecord);
    }

    private async void OnFlextime(object? sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Flextime(ViewModel.GetDefaultFlextimeHours);
            await dialog.ShowDialog(this);
            if (!dialog.IsOk) return;

            ViewModel.AddRecord(dialog.CreateRecord());
            ViewModel.RecalculateAndSaveData();
        }
        catch (Exception exception)
        {
            ViewModel.ReportError("Adding the flextime", exception);
        }
    }

    private async void OnSickDay(object? sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new SickDay(ViewModel.GetHalfSickDayHours);
            await dialog.ShowDialog(this);
            if (!dialog.IsOk) return;

            ViewModel.AddRecord(dialog.CreateRecord());
            ViewModel.RecalculateAndSaveData();
        }
        catch (Exception exception)
        {
            ViewModel.ReportError("Adding the sick day", exception);
        }
    }

    private async void OnPayout(object? sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Payout((decimal)ViewModel.TotalOvertime.TotalHours);
            await dialog.ShowDialog(this);
            if (!dialog.IsOk) return;

            ViewModel.AddRecord(dialog.CreateRecord());
            ViewModel.RecalculateAndSaveData();
        }
        catch (Exception exception)
        {
            ViewModel.ReportError("Adding the payout", exception);
        }
    }

    private async void OnDeleteRecord(object? sender, RoutedEventArgs e)
    {
        var selected = ViewModel.SelectedRecord;
        if (selected is null) return;

        try
        {
            var dialog = new ConfirmDelete(selected);
            await dialog.ShowDialog(this);
            if (!dialog.IsOk) return;

            ViewModel.DeleteRecord(selected);
            ViewModel.RecalculateAndSaveData();
        }
        catch (Exception exception)
        {
            ViewModel.ReportError("Deleting the record", exception);
        }
    }

    private async Task ShowEditRecord(bool editMode, TimeRecord? record)
    {
        if (record is null) return;

        try
        {
            var dialog = new EditRecord(record, editMode);
            await dialog.ShowDialog(this);
            if (!dialog.IsOk) return;
            
            // YIELD THE UI THREAD:
            // This gives the Avalonia Dispatcher a brief moment to process the window 
            // closing messages and fully remove the dialog from the visual tree.
            await Task.Delay(10);

            dialog.Data.CopyTo(record);
            if (editMode) ViewModel.UpdateRecordPosition(record);
            else ViewModel.AddRecord(record);

            ViewModel.RecalculateAndSaveData();
        }
        catch (Exception exception)
        {
            ViewModel.ReportError(editMode ? "Editing the record" : "Adding the record", exception);
        }
    }

    private async void OnExportTimeTrack(object? sender, RoutedEventArgs e)
    {
        try
        {
            var exporter = TimeTrackExporter.CreateDefault();
            var days = ViewModel.ExcelData.ToArray();
            await new ExportTimeTrack(dryRun => exporter.Export(days, dryRun)).ShowDialog(this);
        }
        catch (Exception exception)
        {
            ViewModel.ReportError("Exporting to TimeTrack", exception);
        }
    }

    private async void OnCopyExcelData(object? sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as Button)?.DataContext is not TimeRecordExcel timeRecord)
            {
                return;
            }

            var data = $"{timeRecord.Start}\t{timeRecord.End}\t{timeRecord.BreakText}";

            var clipboard = Clipboard;
            if (clipboard != null) await clipboard.SetTextAsync(data);
        }
        catch
        {
            // Just avoid crash here
        }
    }
}