using System;
using ReactiveUI;
using TimeTracker.Models;

namespace TimeTracker.ViewModels;

/// <summary>
///     Overtime paid out: the hours are subtracted from the overtime on the chosen day
/// </summary>
public class PayoutViewModel : ViewModelBase
{
    private DateOnly _date = DateOnly.FromDateTime(DateTime.Now);
    private decimal? _hours;

    public PayoutViewModel() : this(null)
    {
    }

    /// <param name="availableHours">The current total overtime in hours, null if unknown</param>
    public PayoutViewModel(decimal? availableHours)
    {
        AvailableHours = availableHours;
    }

    public DateOnly Date
    {
        get => _date;
        set => this.RaiseAndSetIfChanged(ref _date, value);
    }

    public decimal? Hours
    {
        get => _hours;
        set
        {
            if (_hours == value) return;
            this.RaiseAndSetIfChanged(ref _hours, value);
            this.RaisePropertyChanged(nameof(Warning));
        }
    }

    /// <summary>
    ///     The current total overtime in hours, null if unknown
    /// </summary>
    public decimal? AvailableHours { get; }

    /// <summary>
    ///     Warning about paying out more than the current overtime, null if the hours are fine
    /// </summary>
    public string? Warning => Hours > AvailableHours
        ? $"More than the current overtime of {AvailableHours:0.##} h, the overtime becomes negative."
        : null;

    public bool IsOk { get; set; }

    public TimeRecord[] CreateRecords()
    {
        return TimeRecord.CreatePayout(Date, Hours ?? 0);
    }
}
