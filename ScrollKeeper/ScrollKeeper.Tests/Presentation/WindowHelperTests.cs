using Avalonia.Controls;
using ScrollKeeper.Presentation.Services;

namespace ScrollKeeper.Tests.Presentation;

public sealed class WindowHelperTests
{
    [Theory]
    [InlineData(WindowState.Minimized, WindowState.Normal, WindowState.Normal)]
    [InlineData(WindowState.Minimized, WindowState.Maximized, WindowState.Maximized)]
    [InlineData(WindowState.Minimized, WindowState.FullScreen, WindowState.FullScreen)]
    [InlineData(WindowState.Minimized, WindowState.Minimized, WindowState.Normal)]
    [InlineData(WindowState.Normal, WindowState.Maximized, WindowState.Normal)]
    [InlineData(WindowState.Maximized, WindowState.Normal, WindowState.Maximized)]
    public void GetRestoreState_ReturnsExpectedState(WindowState current, WindowState beforeMinimized, WindowState expected)
    {
        Assert.Equal(expected, WindowHelper.GetRestoreState(current, beforeMinimized));
    }
}
