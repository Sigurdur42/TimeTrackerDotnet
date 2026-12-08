using System;
using ReactiveUI;
using TimeTracker.Controller;

namespace TimeTracker.ViewModels;

/// <summary>
///     Export to TimeTrack: shows what would be exported, exports on confirmation and shows the result
/// </summary>
public class ExportTimeTrackViewModel : ViewModelBase
{
    private readonly Func<bool, TimeTrackExportResult> _export;
    private string? _error;
    private bool _isDone;
    private string _summary = "";

    public ExportTimeTrackViewModel() : this(_ => new TimeTrackExportResult())
    {
    }

    /// <param name="export">Exports, or only tells what would be exported when the argument (dry run) is true</param>
    public ExportTimeTrackViewModel(Func<bool, TimeTrackExportResult> export)
    {
        _export = export;
        Run(true);
    }

    public string Summary
    {
        get => _summary;
        private set => this.RaiseAndSetIfChanged(ref _summary, value);
    }

    public string? Error
    {
        get => _error;
        private set
        {
            this.RaiseAndSetIfChanged(ref _error, value);
            this.RaisePropertyChanged(nameof(CanExport));
        }
    }

    /// <summary>
    ///     True after the export was done
    /// </summary>
    public bool IsDone
    {
        get => _isDone;
        private set
        {
            this.RaiseAndSetIfChanged(ref _isDone, value);
            this.RaisePropertyChanged(nameof(CanExport));
            this.RaisePropertyChanged(nameof(Title));
        }
    }

    public bool CanExport => !IsDone && Error is null;

    public string Title => IsDone ? "Exported to TimeTrack:" : $"Export the Excel view since {TimeTrackExporter.FirstDay:dd.MM.yyyy} to TimeTrack?";

    public void Export()
    {
        if (!CanExport) return;
        if (Run(false)) IsDone = true;
    }

    private bool Run(bool dryRun)
    {
        try
        {
            Summary = _export(dryRun).Summary;
            Error = null;
            return true;
        }
        catch (Exception exception)
        {
            Error = (dryRun ? "Reading" : "Writing") + $" the TimeTrack database failed: {exception.Message}";
            return false;
        }
    }
}
