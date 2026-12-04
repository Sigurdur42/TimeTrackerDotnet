using TimeTracker.ViewModels;

namespace TimeTracker.Tests;

public class PayoutViewModelTests
{
    [Test]
    public void DefaultsToTodayWithoutHours()
    {
        var target = new PayoutViewModel(12);

        Assert.Multiple(() =>
        {
            Assert.That(target.Date, Is.EqualTo(DateOnly.FromDateTime(DateTime.Now)));
            Assert.That(target.Hours, Is.Null);
            Assert.That(target.AvailableHours, Is.EqualTo(12));
            Assert.That(target.Warning, Is.Null);
            Assert.That(target.IsOk, Is.False);
        });
    }

    [TestCase(10, false)]
    [TestCase(12, false)]
    [TestCase(12.5, true)]
    public void PayingOutMoreThanTheOvertimeIsWarned(decimal hours, bool expectWarning)
    {
        var target = new PayoutViewModel(12);
        var changed = new List<string?>();
        target.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        target.Hours = hours;

        Assert.Multiple(() =>
        {
            Assert.That(target.Warning, expectWarning ? Does.Contain("12 h") : Is.Null);
            Assert.That(changed, Does.Contain(nameof(PayoutViewModel.Warning)));
        });
    }

    [Test]
    public void UnknownOvertimeIsNotWarned()
    {
        var target = new PayoutViewModel { Hours = 100 };

        Assert.That(target.Warning, Is.Null);
    }

    [TestCase(25)]
    [TestCase(100)]
    [TestCase(250.75)]
    public void CreatesOnePayoutRecordOfDateAndHours(decimal hours)
    {
        var target = new PayoutViewModel(300) { Date = new DateOnly(2026, 12, 31), Hours = hours };

        var record = target.CreateRecord();

        Assert.Multiple(() =>
        {
            Assert.That(record.IsPayout, Is.True);
            Assert.That(record.Date, Is.EqualTo(new DateOnly(2026, 12, 31)));
            Assert.That(record.PayoutDuration, Is.EqualTo(TimeSpan.FromHours((double)hours)));
        });
    }
}
