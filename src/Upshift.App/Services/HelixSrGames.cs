using Upshift.Core.Catalog;
using Upshift.Core.Install;
using Upshift.Core.Models;

namespace Upshift.App.Services;

/// <summary>
/// HelixSR (experimental) for the app: whether it's offered on this card and for a game, which games use it, and the
/// safety net: a game set to HelixSR whose files are missing (removed, or a failed or blocked setup) goes back to the
/// upscaler it had before, with a message saying so. Changes go through the same one-change-at-a-time gate as updates.
/// Nothing here ever throws: HelixSR's state must never take Upshift down. State that can't be read counts as
/// "Not set up" (HelixSr.ReadState says why), and never switches a game back on its own.
/// </summary>
public static class HelixSrGames
{
    /// <summary>HelixSR 1.4.3 (kept for the games set up with it).</summary>
    public static HelixSrRelease? Release => AppServices.Catalog.HelixSr;

    // ---------------- HelixSR 3 ----------------

    /// <summary>The HelixSR 3 release Upshift has checked (catalog "helixSr3").</summary>
    public static HelixSr3Release? Release3 => AppServices.Catalog.HelixSr3;
    public static Core.Store.StoreEntry? Entry => StoreService.Store.Find("helixsr");

    /// <summary>This card's HelixSR modes with their levels (the Store's HelixSR entry: HelixSR's own GPU table).</summary>
    public static List<HelixMode> Modes
    {
        get
        {
            try { return HelixSr3.ModesFor(AppServices.EffectiveGpu, Entry); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return new(); }
        }
    }

    public static string? WhyNot => HelixSr3.WhyNot(AppServices.EffectiveGpu, Entry);

    /// <summary>The modes offered in a game: Direct3D 12, no anti-cheat, OptiScaler from Upshift (checked by the caller).</summary>
    public static List<HelixMode> ModesFor(GameInfo game) =>
        game.Api.HasFlag(GraphicsApi.D3D12) && !game.HasAntiCheat ? Modes : new();

    /// <summary>Games switched to HelixSR Scaler.</summary>
    public static List<GameInfo> ScalerGames()
    {
        try
        {
            return AppServices.Library.Current.Where(g => g.TargetDir is { } dir && HelixSr3.IsScaler(OptiScalerInstaller.ReadManifest(dir))).ToList();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return new(); }
    }

    /// <summary>Messages about games switched back from HelixSR, for the Library's notice (raised on the UI thread).</summary>
    public static event Action<IReadOnlyList<string>>? Notices;

    public static void RaiseNotices(IReadOnlyList<string> messages)
    {
        if (messages.Count > 0) Notices?.Invoke(messages);
    }

    public static string FilesDir => HelixSr.FilesDir(AppServices.DataDir);

    /// <summary>The card the screens describe (a pretend one when set), with the developer testing switch.</summary>
    public static HelixSrCard Card
    {
        get
        {
            try
            {
                return Release is { } r ? HelixSr.ForCard(AppServices.EffectiveGpu, r, AppServices.ShowHelixSrForTesting, AppServices.OfficialFsr4)
                                        : new HelixSrCard(false, false, "Not available: this catalog has no HelixSR entry.");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return new HelixSrCard(false, false, $"Not available: {Helpers.ScreenText.Clean(ex.Message)}");
            }
        }
    }

    /// <summary>HelixSR's state on this PC (never throws).</summary>
    public static HelixSrState State => HelixSr.ReadState(AppServices.DataDir);

    public static HelixSrInstalled? Installed => State.Installed;

    /// <summary>The per-game option: an offered card, a Direct3D 12 game without anti-cheat (OptiScaler installed is checked by the caller).</summary>
    public static bool OfferedFor(GameInfo game)
    {
        try { return Release is not null && HelixSr.OfferedFor(game, Card); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    private static IniFile? Ini(GameInfo game)
    {
        try
        {
            if (game.TargetDir is not { } dir || OptiScalerInstaller.ReadManifest(dir) is not { Removed: false }) return null;
            var path = Path.Combine(dir, "OptiScaler.ini");
            return File.Exists(path) ? IniFile.Load(path) : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }   // a locked or unreadable ini: not known to use HelixSR
    }

    public static bool InUse(GameInfo game) => Ini(game) is { } ini && HelixSr.InUse(ini, AppServices.DataDir);

    public static List<GameInfo> GamesUsingIt()
    {
        try { return AppServices.Library.Current.Where(InUse).ToList(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return new List<GameInfo>(); }
    }

    /// <summary>The upscaler the game had before HelixSR, as offered on this PC's card now (Automatic when it isn't).</summary>
    public static UpscalerChoice PreviousChoice(GameInfo game)
    {
        var choices = OptiScalerOptions.Upscalers(AppServices.Gpu, game.Api, AppServices.Catalog.Fsr4, int8On: false);
        var id = HelixSr.PreviousChoice(AppServices.DataDir, game.Id);
        return choices.FirstOrDefault(c => c.Id == id && c.Id != HelixSr.ChoiceId) ?? choices[0];
    }

    /// <summary>
    /// Switches the game from HelixSR back to its previous upscaler: OptiScaler's own FidelityFX paths come back (that
    /// choice's values put both back). Returns the message to show.
    /// </summary>
    public static async Task<string> SwitchBackAsync(GameInfo game, string why)
    {
        try
        {
            var previous = PreviousChoice(game);
            var plan = new InstallPlan
            {
                Operation = InstallOperation.Configure,
                GameId = game.Id,
                GameName = game.Name,
                TargetDir = game.TargetDir!,
                IniSettings = previous.Settings.ToList()
            };
            var result = await GameUpdates.RunExclusiveAsync(game, () => InstallRunner.RunAsync(plan));
            if (result.Success)
            {
                HelixSr.SetPreviousChoice(AppServices.DataDir, game.Id, null);
                return $"{game.Name}: {why}, so it was switched back to {previous.Label}.";
            }
            return $"{game.Name} is set to HelixSR, but {why}, and switching it back to {previous.Label} failed: {result.Message} " +
                   "Choose another upscaler in its OptiScaler options.";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return $"{game.Name} is set to HelixSR, but {why}, and switching it back failed: {Helpers.ScreenText.Clean(ex.Message)} Choose another upscaler in its OptiScaler options.";
        }
    }

    /// <summary>Every game set to HelixSR while one of its files is missing goes back to its previous upscaler.</summary>
    public static async Task<List<string>> CheckAllAsync()
    {
        var messages = new List<string>();
        try
        {
            if (HelixSr.MissingFile(AppServices.DataDir) is not { } missing) return messages;
            foreach (var game in GamesUsingIt())
                messages.Add(await SwitchBackAsync(game, $"HelixSR's {missing} is missing"));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            messages.Add($"Upshift couldn't check the games set to HelixSR: {Helpers.ScreenText.Clean(ex.Message)}");
        }
        return messages;
    }

    // ---------------- the safety net after a bad exit ----------------

    private static string PausedPath => Path.Combine(AppServices.DataDir, "helixsr-paused.json");

    /// <summary>Games HelixSR was switched off in after a bad exit, with the upscaler each went back to.</summary>
    public static Dictionary<string, string> Paused
    {
        get
        {
            try
            {
                return File.Exists(PausedPath)
                    ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(PausedPath)) ?? new()
                    : new();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return new(); }
        }
    }

    private static void SavePaused(Dictionary<string, string> paused)
    {
        try
        {
            if (paused.Count == 0) { if (File.Exists(PausedPath)) File.Delete(PausedPath); return; }
            File.WriteAllText(PausedPath, System.Text.Json.JsonSerializer.Serialize(paused));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    public static void ClearPaused() => SavePaused(new());

    /// <summary>
    /// At start-up, when the last session didn't close properly and HelixSR is set up: every game using it goes back to
    /// its previous upscaler (HelixSR might have been the cause), and is remembered, so "Turn HelixSR back on" can put
    /// HelixSR back in exactly those games.
    /// </summary>
    public static async Task<List<string>> PauseAfterBadExitAsync()
    {
        var messages = new List<string>();
        try
        {
            if (!RunMarker.LastRunEndedBadly || !State.IsSetUp) return messages;
            var paused = Paused;
            foreach (var game in GamesUsingIt())
            {
                var previous = PreviousChoice(game).Id;
                var message = await SwitchBackAsync(game, "Upshift didn't close properly last time");
                if (!InUse(game))
                {
                    paused[game.Id] = previous;
                    message += " HelixSR stays off there, to be safe, until you turn it back on.";
                }
                messages.Add(message);
            }
            SavePaused(paused);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            messages.Add($"Upshift couldn't switch HelixSR off after the last session ended badly: {Helpers.ScreenText.Clean(ex.Message)}");
        }
        return messages;
    }

    /// <summary>"Turn HelixSR back on": HelixSR again in the games it was switched off in (still offered and set up).</summary>
    public static async Task<List<string>> ResumeAsync()
    {
        var messages = new List<string>();
        try
        {
            if (!State.IsSetUp)
            {
                messages.Add("HelixSR isn't set up any more, so it can't be turned back on.");
                ClearPaused();
                return messages;
            }
            foreach (var (gameId, previous) in Paused)
            {
                if (AppServices.Library.Current.FirstOrDefault(g => g.Id == gameId) is not { } game) continue;
                if (!OfferedFor(game)) { messages.Add($"{game.Name}: HelixSR isn't offered for this game on this card now, so it stays on its upscaler."); continue; }
                HelixSr.SetPreviousChoice(AppServices.DataDir, game.Id, previous);
                var plan = new InstallPlan
                {
                    Operation = InstallOperation.Configure, GameId = game.Id, GameName = game.Name, TargetDir = game.TargetDir!,
                    IniSettings = HelixSr.Settings(FilesDir)
                };
                var result = await GameUpdates.RunExclusiveAsync(game, () => InstallRunner.RunAsync(plan));
                messages.Add(result.Success ? $"{game.Name}: HelixSR is the upscaler again." : $"{game.Name}: HelixSR couldn't be turned back on: {result.Message}");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            messages.Add($"HelixSR couldn't be turned back on: {Helpers.ScreenText.Clean(ex.Message)}");
        }
        ClearPaused();
        return messages;
    }

    /// <summary>One game: switched back when it's set to HelixSR and a file is missing; null when nothing was needed.</summary>
    public static async Task<string?> CheckAsync(GameInfo game)
    {
        try
        {
            if (!InUse(game) || HelixSr.MissingFile(AppServices.DataDir) is not { } missing) return null;
            return await SwitchBackAsync(game, $"HelixSR's {missing} is missing");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }
}
