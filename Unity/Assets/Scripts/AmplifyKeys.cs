using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// One-line keyboard check that works whichever Active Input Handling the project uses.
/// This project is set to the new Input System only, so the legacy Input class must not be called.
/// Usage: if (AmplifyKeys.Down('O')) ...      (letters and digits; digits also match the numpad; the Game view needs focus)
/// </summary>
public static class AmplifyKeys
{
    public static bool Down(char letter)
    {
        string name = char.ToUpperInvariant(letter).ToString();
        bool digit = letter >= '0' && letter <= '9';
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return false;
        if (digit)
        {
            bool top = Enum.TryParse("Digit" + name, out Key dk) && kb[dk].wasPressedThisFrame;
            bool pad = Enum.TryParse("Numpad" + name, out Key nk) && kb[nk].wasPressedThisFrame;
            return top || pad;
        }
        if (!Enum.TryParse(name, out Key key)) return false;
        return kb[key].wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        if (digit)
            return (Enum.TryParse("Alpha" + name, out KeyCode ak) && Input.GetKeyDown(ak))
                || (Enum.TryParse("Keypad" + name, out KeyCode pk) && Input.GetKeyDown(pk));
        if (!Enum.TryParse(name, out KeyCode code)) return false;
        return Input.GetKeyDown(code);
#else
        return false;
#endif
    }
}