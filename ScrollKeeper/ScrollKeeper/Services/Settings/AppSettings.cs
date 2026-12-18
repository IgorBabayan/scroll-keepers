namespace ScrollKeeper.Services.Settings;

/// <summary>User preferences persisted between application runs.</summary>
/// <remarks>
/// The defaults are constructor defaults on purpose: the source-generated JSON reader (the only one in the
/// Native AOT build) applies them to values missing from settings.json, while it would reset
/// <c>{ get; init; } = value</c> properties to <c>false</c> / <c>0</c>.
/// </remarks>
/// <param name="AddonsFolderPath">
/// The game's AddOns folder, e.g. <c>Documents\Elder Scrolls Online\live\AddOns</c>.
/// <c>null</c> uses the folder found by <see cref="EsoPaths.FindAddonsFolder"/>.
/// </param>
/// <param name="AutoUpdate">
/// When enabled, the latest GitHub release is checked on every start and, if newer,
/// downloaded, installed and the app restarted automatically.
/// </param>
/// <param name="RestartDelaySeconds">
/// Countdown (in seconds) shown before the app closes to install a downloaded update.
/// 0 restarts immediately.
/// </param>
public sealed record AppSettings(
    string? AddonsFolderPath = null,
    bool AutoUpdate = true,
    int RestartDelaySeconds = 5)
{
    /// <summary>Longest allowed delay for <see cref="RestartDelaySeconds"/>.</summary>
    public const int MaxRestartDelaySeconds = 300;
}
