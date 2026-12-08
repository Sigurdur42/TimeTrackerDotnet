using TimeTracker.Controller;

namespace TimeTracker.Tests;

public class WindowPlacementStoreTests
{
    private static readonly ScreenInfo Laptop = new(0, 0, 1920, 1200, 0, 0, 1920, 1152, 1.25, true);
    private static readonly ScreenInfo External = new(1920, 0, 2560, 1440, 1920, 0, 2560, 1392, 1, false);

    private string _directory = null!;
    private string File => Path.Combine(_directory, WindowPlacementStore.FileName);

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "WindowPlacementStoreTests", Guid.NewGuid().ToString("N"));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    [Test]
    public void PlacementIsStoredForEachMonitorSetup()
    {
        var store = new WindowPlacementStore(File);
        store.Set([Laptop], new WindowPlacement(100, 100, 800, 600, false));
        store.Set([Laptop, External], new WindowPlacement(2000, 50, 1600, 1000, true));
        store.Save();

        var loaded = new WindowPlacementStore(File);

        Assert.Multiple(() =>
        {
            Assert.That(loaded.Get([Laptop]), Is.EqualTo(new WindowPlacement(100, 100, 800, 600, false)));
            Assert.That(loaded.Get([Laptop, External]), Is.EqualTo(new WindowPlacement(2000, 50, 1600, 1000, true)));
        });
    }

    [Test]
    public void UnknownMonitorSetupHasNoPlacement()
    {
        var store = new WindowPlacementStore(File);
        store.Set([Laptop, External], new WindowPlacement(2000, 50, 1600, 1000, false));

        Assert.That(store.Get([Laptop]), Is.Null);
    }

    [Test]
    public void KeyDoesNotDependOnTheOrderOfTheMonitors()
    {
        Assert.That(WindowPlacementStore.CreateKey([External, Laptop]), Is.EqualTo(WindowPlacementStore.CreateKey([Laptop, External])));
    }

    [Test]
    public void KeyContainsNumberResolutionAndScaling()
    {
        var key = WindowPlacementStore.CreateKey([Laptop, External]);

        Assert.Multiple(() =>
        {
            Assert.That(key, Is.EqualTo("2:0,0,1920x1200@1.25*|1920,0,2560x1440@1"));
            Assert.That(WindowPlacementStore.CreateKey([Laptop with { Width = 2560, Height = 1600 }]), Is.Not.EqualTo(WindowPlacementStore.CreateKey([Laptop])), "Resolution");
            Assert.That(WindowPlacementStore.CreateKey([Laptop with { Scaling = 1.5 }]), Is.Not.EqualTo(WindowPlacementStore.CreateKey([Laptop])), "Scaling");
            Assert.That(WindowPlacementStore.CreateKey([External with { X = -2560 }, Laptop]), Is.Not.EqualTo(WindowPlacementStore.CreateKey([Laptop, External])), "Arrangement");
        });
    }

    [Test]
    public void PlacementOutsideOfTheMonitorsIsIgnored()
    {
        var store = new WindowPlacementStore(File);
        store.Set([Laptop], new WindowPlacement(3000, 100, 800, 600, false));

        Assert.That(store.Get([Laptop]), Is.Null);
    }

    [TestCase(0, 0, true)]
    [TestCase(-40, 0, true)]
    [TestCase(-60, 0, false)]
    [TestCase(100, 1150, false)]
    [TestCase(100, -20, false)]
    public void TitleBarMustBeOnAMonitor(int x, int y, bool visible)
    {
        Assert.That(WindowPlacementStore.IsVisible(new WindowPlacement(x, y, 800, 600, false), [Laptop]), Is.EqualTo(visible));
    }

    [Test]
    public void InvalidFileIsIgnored()
    {
        Directory.CreateDirectory(_directory);
        System.IO.File.WriteAllText(File, "{ not json");

        var store = new WindowPlacementStore(File);

        Assert.That(store.Get([Laptop]), Is.Null);
    }

    [Test]
    public void NoMonitorsHaveNoPlacement()
    {
        var store = new WindowPlacementStore(File);
        store.Set([], new WindowPlacement(0, 0, 800, 600, false));

        Assert.That(store.Get([]), Is.Null);
    }
}
