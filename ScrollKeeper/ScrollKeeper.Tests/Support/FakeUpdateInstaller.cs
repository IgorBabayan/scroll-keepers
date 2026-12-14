using ScrollKeeper.Services.Updates;

namespace ScrollKeeper.Tests.Support;

/// <summary>Records what would be installed instead of starting an installer.</summary>
public sealed class FakeUpdateInstaller(bool canInstall = true) : IUpdateInstaller
{
    public bool CanInstall { get; set; } = canInstall;

    public List<string> Launched { get; } = [];

    public void Launch(string packagePath) => Launched.Add(packagePath);
}
