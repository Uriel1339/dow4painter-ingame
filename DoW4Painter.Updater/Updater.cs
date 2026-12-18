using BepInEx;
using BepInEx.Preloader.Core.Patching;

namespace DoW4Painter.Updater;

/// <summary>
/// Runs before the game loads its plugins. With AutoUpdate on (the default) it checks GitHub at most every CheckHours
/// for a newer DoW4 Painter In-Game and installs it (<see cref="UpdateCheck"/>), so the game starts on the new version.
/// It never stops the game from starting: a failure is logged and the installed version runs.
/// Settings: BepInEx/config/com.dow4painter.updater.cfg.
/// </summary>
[PatcherPluginInfo("com.dow4painter.updater", "DoW4 Painter Updater", "0.12.0")]
public class Updater : BasePatcher
{
  public override void Initialize()
  {
    var on = Config.Bind("Updates", "AutoUpdate", true,
      "Before the game starts, check GitHub for a newer DoW4 Painter In-Game and install it. Set to false to update by hand from Nexus Mods or GitHub.");
    var hours = Config.Bind("Updates", "CheckHours", 6, "Hours between update checks.");
    if (!on.Value)
    {
      Log.LogInfo("Auto-update is off");
      return;
    }
    UpdateCheck.Run(Paths.GameRootPath, Path.Combine(Paths.BepInExRootPath, "cache", "dow4painter-update-check.txt"), TimeSpan.FromHours(Math.Max(1, hours.Value)),
      Log.LogInfo, Log.LogWarning);
  }
}
