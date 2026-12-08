using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TimeTracker.Controller;
using TimeTracker.ViewModels;

namespace TimeTracker.Views;

public partial class ExportTimeTrack : Window
{
    private readonly ExportTimeTrackViewModel _viewModel;

    public ExportTimeTrack() : this(_ => new TimeTrackExportResult())
    {
    }

    /// <param name="export">Exports, or only tells what would be exported when the argument (dry run) is true</param>
    public ExportTimeTrack(Func<bool, TimeTrackExportResult> export)
    {
        InitializeComponent();
        _viewModel = new ExportTimeTrackViewModel(export);
        DataContext = _viewModel;
    }

    private void OnExport(object? sender, RoutedEventArgs e)
    {
        _viewModel.Export();
    }

    private void OnClose(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
