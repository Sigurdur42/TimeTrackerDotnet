using Avalonia.Controls;
using Avalonia.Interactivity;
using TimeTracker.Models;
using TimeTracker.ViewModels;

namespace TimeTracker.Views;

public partial class Payout : Window
{
    private readonly PayoutViewModel _viewModel;

    public Payout() : this(null)
    {
    }

    /// <param name="availableHours">The current total overtime in hours, null if unknown</param>
    public Payout(decimal? availableHours)
    {
        InitializeComponent();
        _viewModel = new PayoutViewModel(availableHours);
        DataContext = _viewModel;
    }

    public bool IsOk => _viewModel.IsOk;

    public TimeRecord[] CreateRecords()
    {
        return _viewModel.CreateRecords();
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.Hours is not > 0) return;

        _viewModel.IsOk = true;
        Close(true);
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        _viewModel.IsOk = false;
        Close(false);
    }
}
