using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// One-line keyboard check that works whichever Active Input Handling the project uses.
/// This project is set to the new Input System only, so the legacy Input class must not be called.
/// Usage: if (AmplifyKeys.Down('H')) ...      (letters only; the Game view needs focus)
/// </summary>
public static class AmplifyKeys
{
    public static bool Down(char letter)
    {
        string name = char.ToUpperInvariant(letter).ToString();
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return false;
        if (!Enum.TryParse(name, out Key key)) return false;
        return kb[key].wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        if (!Enum.TryParse(name, out KeyCode code)) return false;
        return Input.GetKeyDown(code);
#else
        return false;
#endif
    }
}