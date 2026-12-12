using Xunit;
using StudyDocumentManager.Core.Services;

namespace StudyDocumentManager.Tests;

public class TestScreenPolicyTests
{
    [Fact]
    public void ExactDeviceNameMatchesPrefixedScreenName()
    {
        var screens = new List<string?> { @"\\.\DISPLAY2", @"\\.\DISPLAY1" };

        var index = TestScreenPolicy.PickScreenIndex(screens, "DISPLAY1");

        Assert.Equal(1, index);
    }

    [Fact]
    public void MatchIsCaseInsensitive()
    {
        var screens = new List<string?> { @"\\.\DISPLAY2", @"\\.\display1" };

        var index = TestScreenPolicy.PickScreenIndex(screens, "DISPLAY1");

        Assert.Equal(1, index);
    }

    [Fact]
    public void NoMatchFallsBackToLastIndex()
    {
        var screens = new List<string?> { @"\\.\DISPLAY2", @"\\.\DISPLAY3" };

        var index = TestScreenPolicy.PickScreenIndex(screens, "DISPLAY1");

        Assert.Equal(1, index);
    }

    [Fact]
    public void NullDeviceFallsBackToLastIndex()
    {
        var screens = new List<string?> { @"\\.\DISPLAY2", @"\\.\DISPLAY1" };

        var index = TestScreenPolicy.PickScreenIndex(screens, null);

        Assert.Equal(1, index);
    }

    [Fact]
    public void EmptyDeviceFallsBackToLastIndex()
    {
        var screens = new List<string?> { @"\\.\DISPLAY2", @"\\.\DISPLAY1", @"\\.\DISPLAY3" };

        var index = TestScreenPolicy.PickScreenIndex(screens, string.Empty);

        Assert.Equal(2, index);
    }

    [Fact]
    public void EmptyScreenListReturnsMinusOne()
    {
        var screens = new List<string?>();

        var index = TestScreenPolicy.PickScreenIndex(screens, "DISPLAY1");

        Assert.Equal(-1, index);
    }

    [Fact]
    public void PicksFirstMatchAmongMultipleScreens()
    {
        var screens = new List<string?> { @"\\.\DISPLAY2", @"\\.\DISPLAY1", @"\\.\DISPLAY1" };

        var index = TestScreenPolicy.PickScreenIndex(screens, "DISPLAY1");

        Assert.Equal(1, index);
    }
}
