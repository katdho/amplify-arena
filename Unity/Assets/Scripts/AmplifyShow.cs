using UnityEngine;

/// <summary>
/// Shared names, colours and OSC addresses for the AMPLIFY Commercial Sandbox, so every script
/// (HUD, arena screens, camera rig, lights, crowd) agrees on stage ids, section tints and the winner.
///
/// Stage ids come from TouchDesigner on /crowd/stage (amplify_build.py, slide 29):
///   0 LIVE  1 BREAK IN  2 CHALLENGE  3 AMBIENT  4 COUNTDOWN  5 RETURN  6 FINALE
/// </summary>
public static class AmplifyShow
{
    public const int Live = 0, BreakIn = 1, Challenge = 2, Ambient = 3, Countdown = 4, Return = 5, Finale = 6;

    public static readonly string[] StageNames =
        { "LIVE", "BREAK IN", "CHALLENGE", "AMBIENT", "COUNTDOWN", "RETURN TO LIVE", "FINALE" };

    public static readonly string[] Letters = { "A", "B", "C", "D" };

    // Same tints as ArenaVisualDriver's zones, CrowdAudience and the TouchDesigner shaders.
    public static readonly Color[] Tints =
    {
        new Color(1f, 0.3f, 0.3f), new Color(0.3f, 0.5f, 1f), new Color(0.3f, 1f, 0.5f), new Color(1f, 0.85f, 0.3f)
    };

    // WWE-style broadcast palette for the screen graphics.
    public static readonly Color Red = new Color(0.843f, 0.094f, 0.165f);      // #D7182A
    public static readonly Color Blue = new Color(0.004f, 0.4f, 1f);           // #0166FF

    public static readonly string[] LevelAddr = { "/sectionA/level", "/sectionB/level", "/sectionC/level", "/sectionD/level" };
    public static readonly string[] ScoreAddr = { "/sectionA/score", "/sectionB/score", "/sectionC/score", "/sectionD/score" };

    public static int Stage(CrowdOscReceiver rx) =>
        rx == null ? Live : Mathf.Clamp(Mathf.RoundToInt(rx.Get("/crowd/stage", 0f)), 0, StageNames.Length - 1);

    public static float Remaining(CrowdOscReceiver rx) => rx == null ? 0f : Mathf.Max(0f, rx.Get("/break/remaining", 0f));

    /// <summary>-1 = no winner yet, otherwise 0..3.</summary>
    public static int Winner(CrowdOscReceiver rx) =>
        rx == null ? -1 : Mathf.Clamp(Mathf.RoundToInt(rx.Get("/break/winner", -1f)), -1, 3);

    public static float Flood(CrowdOscReceiver rx) => rx == null ? 0f : Mathf.Clamp01(rx.Get("/break/flood", 0f));

    /// <summary>Winner tint and how strongly it should take over (0 when nothing is flooding).</summary>
    public static float WinnerFlood(CrowdOscReceiver rx, out Color tint)
    {
        int w = Winner(rx);
        tint = w >= 0 ? Tints[w] : Color.white;
        return w >= 0 ? Flood(rx) : 0f;
    }

    public static bool InBreak(int stage) => stage >= BreakIn && stage <= Countdown;

    // ------------------------------------------------------------------ match clock + phase timer
    // Match clock: counts UP while the match is live and PAUSES for the commercial break (the in-ring action
    // stops). TouchDesigner owns it (/match/time) so it always agrees with the automatic break schedule; the
    // local count below is only a fallback for an older TouchDesigner network.
    // Phase timer: seconds left in the current phase (/phase/remaining), e.g. CHALLENGE 0:48 -> 0:00, then
    // AMBIENT starts. In LIVE it is the time until the next automatic break. Fallback: counted locally from
    // the stage change with the demo-timing lengths.
    static float matchSeconds;
    static int matchFrame = -1, phaseStage = -1;
    static float phaseStart;

    /// <summary>Demo-timing phase lengths (LIVE has none), used only when TouchDesigner does not send them.</summary>
    public static readonly float[] DefaultPhaseLength = { 0f, 12f, 48f, 10f, 20f, 6f, 0f };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { matchSeconds = 0f; matchFrame = -1; phaseStage = -1; phaseStart = 0f; }

    // Keep running when another window (TouchDesigner, OBS) has focus, in the editor and in builds,
    // whatever the Player setting says.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void KeepRunningInBackground() { Application.runInBackground = true; }

    public static void SetMatchSeconds(float s) { matchSeconds = Mathf.Max(0f, s); }

    static void Tick(CrowdOscReceiver rx)
    {
        if (Time.frameCount == matchFrame) return;
        matchFrame = Time.frameCount;
        int st = Stage(rx);
        if (st != phaseStage) { phaseStage = st; phaseStart = Time.time; }
        if (st == Live || st == Finale) matchSeconds += Time.deltaTime;
    }

    public static float MatchSeconds(CrowdOscReceiver rx)
    {
        Tick(rx);
        if (rx != null && rx.Has("/match/time")) return Mathf.Max(0f, rx.Get("/match/time"));
        return matchSeconds;
    }

    /// <summary>Seconds left in the current phase (LIVE: until the next automatic break, 0 if none).</summary>
    public static float PhaseRemaining(CrowdOscReceiver rx)
    {
        Tick(rx);
        if (rx != null && rx.Has("/phase/remaining")) return Mathf.Max(0f, rx.Get("/phase/remaining"));
        int st = Stage(rx);
        return Mathf.Max(0f, DefaultPhaseLength[st] - (Time.time - phaseStart));
    }

    public static float PhaseLength(CrowdOscReceiver rx)
    {
        if (rx != null && rx.Has("/phase/length")) return Mathf.Max(0f, rx.Get("/phase/length"));
        return DefaultPhaseLength[Stage(rx)];
    }

    /// <summary>One-line description of each phase, shown on the board and in the banner.</summary>
    public static string Describe(int stage)
    {
        switch (stage)
        {
            case Live: return "Match in progress - the arena stays calm and steady";
            case BreakIn: return "Commercial in - the host sets up section vs section";
            case Challenge: return "Sections compete - the loudest section takes the arena";
            case Ambient: return "Visual reset - the energy settles before the final push";
            case Countdown: return "Final push - everything the crowd has left";
            case Return: return "Winner's colour floods the arena - the match resumes";
            case Finale: return "Main event close - one shared arena";
            default: return "";
        }
    }

    /// <summary>"12:04" style elapsed clock (rounds down).</summary>
    public static string ClockUp(float seconds)
    {
        int s = Mathf.FloorToInt(Mathf.Max(0f, seconds));
        return (s / 60) + ":" + (s % 60).ToString("00");
    }

    /// <summary>"1:05" style clock, rounding up so it reads 0:01 until the cue.</summary>
    public static string Clock(float seconds)
    {
        int s = Mathf.CeilToInt(Mathf.Max(0f, seconds));
        return (s / 60) + ":" + (s % 60).ToString("00");
    }

    /// <summary>Host prompt for each stage, also used as the on-screen caption (accessibility slide).</summary>
    public static string Prompt(int stage, int winner)
    {
        switch (stage)
        {
            case BreakIn: return "COMMERCIAL SANDBOX\nSECTION VS SECTION - GET READY";
            case Challenge: return "MAKE SOME NOISE!\nLOUDEST SECTION TAKES THE ARENA";
            case Ambient: return "HOLD IT... BREATHE...\nFINAL PUSH COMING";
            case Countdown: return "EVERYTHING YOU'VE GOT!";
            case Return: return winner >= 0 ? "SECTION " + Letters[winner] + " WINS\nBACK TO THE MATCH" : "BACK TO THE MATCH";
            case Finale: return "THANK YOU\nYOU WERE THE SHOW";
            default: return "";
        }
    }

    /// <summary>Bold condensed OS font (Impact on Windows), falling back to Unity's built-in font.</summary>
    public static Font DisplayFont()
    {
        if (displayFont != null) return displayFont;
        try { displayFont = Font.CreateDynamicFontFromOSFont(new[] { "Impact", "Haettenschweiler", "Arial Black", "Arial" }, 64); }
        catch { displayFont = null; }
        if (displayFont == null) displayFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        return displayFont;
    }

    static Font displayFont;
}
