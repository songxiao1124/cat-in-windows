using System;
using System.Windows.Forms;

namespace CatInWindows
{
    internal enum InputDeviceKind { None, Keyboard, Mouse }

    // A snapshot for the on-screen props. Only held controls and one short tap per
    // device survive a message. Nothing here is serialized or passed to another process.
    internal sealed class InputFeedback
    {
        internal const int NumEnter = 0x100;
        private const double Pulse = .32;
        private readonly bool[] keys = new bool[NumEnter + 1];
        private readonly int[] asyncKey = new int[NumEnter + 1];
        private readonly bool[] buttons = new bool[7];
        private int heldKeys, heldButtons, keyPulse, chordModifiers, buttonPulse, wheel, revision;
        private double keyUntil, buttonUntil, wheelUntil, keyboardUntil, mouseUntil, lastKeyDown;
        private InputDeviceKind preferred;

        internal int Revision { get { return revision; } }
        private void Change() { unchecked { revision++; } }

        internal void Clear()
        {
            Array.Clear(keys, 0, keys.Length);
            Array.Clear(asyncKey, 0, asyncKey.Length);
            Array.Clear(buttons, 0, buttons.Length);
            heldKeys = heldButtons = keyPulse = chordModifiers = buttonPulse = wheel = 0;
            keyUntil = buttonUntil = wheelUntil = keyboardUntil = mouseUntil = lastKeyDown = double.NegativeInfinity;
            preferred = InputDeviceKind.None;
            Change();
        }

        internal InputFeedback() { Clear(); }

        internal static int PhysicalKey(int scan, int flags, int vk)
        {
            if (vk <= 0 || vk >= 255 || vk == 0xE7 || scan == 0xFF) return 0;
            bool extended = (flags & 2) != 0;
            if (vk == 0x10) return extended ? 0 : scan == 0x36 ? 0xA1 : 0xA0;
            if (vk == 0x11) return (flags & 4) != 0 ? 0 : extended ? 0xA3 : 0xA2;
            if (vk == 0x12) return extended ? 0xA5 : 0xA4;
            if (vk == 0x0D && extended) return NumEnter;
            if (!extended && ((vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0x0C))
            {
                switch (scan)
                {
                    case 0x47: return 0x67;
                    case 0x48: return 0x68;
                    case 0x49: return 0x69;
                    case 0x4B: return 0x64;
                    case 0x4C: return 0x65;
                    case 0x4D: return 0x66;
                    case 0x4F: return 0x61;
                    case 0x50: return 0x62;
                    case 0x51: return 0x63;
                    case 0x52: return 0x60;
                    case 0x53: return 0x6E;
                }
            }
            return vk;
        }

        internal void Keyboard(int id, int vk, bool down, double now)
        {
            if (id <= 0 || id >= keys.Length) return;
            // Pause may produce only a make packet on PC keyboards.
            bool held = down && id != 0x13;
            if (keys[id] != held)
            {
                keys[id] = held;
                heldKeys += held ? 1 : -1;
                asyncKey[id] = held ? (id >= 0xA0 && id <= 0xA5 ? id : vk) : 0;
                Change();
            }
            if (!down) return;
            int modifiers = 0;
            if (!Modifier(id))
            {
                for (int i = 0xA0; i <= 0xA5; i++)
                    if (keys[i]) modifiers |= ModifierBit(i);
                if (keys[0x5B]) modifiers |= ModifierBit(0x5B);
                if (keys[0x5C]) modifiers |= ModifierBit(0x5C);
            }
            if (keyPulse != id || chordModifiers != modifiers || preferred != InputDeviceKind.Keyboard) Change();
            keyPulse = id;
            chordModifiers = modifiers;
            keyUntil = now + Pulse;
            lastKeyDown = now;
            KeyboardActivity(now);
        }

        internal void KeyboardActivity(double now)
        {
            if (preferred != InputDeviceKind.Keyboard || keyboardUntil <= now) Change();
            preferred = InputDeviceKind.Keyboard;
            keyboardUntil = now + .95;
        }

        internal void Button(int button, bool down, double now)
        {
            if (buttons[button] != down)
            {
                buttons[button] = down;
                heldButtons += down ? 1 : -1;
                Change();
            }
            if (!down) return;
            if (buttonPulse != button || wheel != 0) Change();
            buttonPulse = button;
            buttonUntil = now + Pulse;
            wheel = 0;
            MouseActivity(now, true);
        }

        internal void Scroll(int direction, double now)
        {
            if (wheel != direction || wheelUntil <= now) Change();
            wheel = direction;
            wheelUntil = now + .42;
            MouseActivity(now, true);
        }

        internal void MouseActivity(double now, bool deliberate)
        {
            // Tiny incidental pointer movements during a key strike shouldn't hide the key.
            if (!deliberate && preferred == InputDeviceKind.Keyboard && now - lastKeyDown < .20) return;
            if (preferred != InputDeviceKind.Mouse || mouseUntil <= now) Change();
            preferred = InputDeviceKind.Mouse;
            mouseUntil = now + .85;
        }

        internal int VisualRevision(double now)
        {
            if (keyPulse != 0 && now >= keyUntil && (!keys[keyPulse] || chordModifiers != 0))
            {
                if (!keys[keyPulse]) keyPulse = 0;
                chordModifiers = 0;
                Change();
            }
            if (buttonPulse != 0 && now >= buttonUntil && !buttons[buttonPulse]) { buttonPulse = 0; Change(); }
            if (wheel != 0 && now >= wheelUntil) { wheel = 0; Change(); }
            return revision;
        }

        internal InputDeviceKind Device(double now)
        {
            bool keyboard = heldKeys != 0 || now < keyboardUntil;
            bool mouse = heldButtons != 0 || now < mouseUntil;
            if (preferred == InputDeviceKind.Keyboard && keyboard) return preferred;
            if (preferred == InputDeviceKind.Mouse && mouse) return preferred;
            return keyboard ? InputDeviceKind.Keyboard : mouse ? InputDeviceKind.Mouse : InputDeviceKind.None;
        }

        internal bool KeyLit(int key, double now)
        {
            return key > 0 && key < keys.Length && (keys[key] ||
                (now < keyUntil && (key == keyPulse || (chordModifiers & ModifierBit(key)) != 0)));
        }

        internal bool MouseLit(int button, double now)
        {
            return button > 0 && button < buttons.Length && (buttons[button] || (button == buttonPulse && now < buttonUntil));
        }

        internal int Wheel(double now) { return now < wheelUntil ? wheel : 0; }

        // The caller supplies GetAsyncKeyState only for controls already marked
        // down. This recovers lost breaks without polling the rest of the keyboard.
        internal void ReleaseMissing(Func<int, bool> stillDown)
        {
            if (heldKeys != 0)
                for (int i = 1; i < keys.Length; i++)
                    if (keys[i] && !stillDown(asyncKey[i]))
                    { keys[i] = false; asyncKey[i] = 0; heldKeys--; Change(); }
            if (heldButtons != 0)
                for (int i = 1; i < buttons.Length; i++)
                    if (buttons[i] && !stillDown(i))
                    { buttons[i] = false; heldButtons--; Change(); }
        }

        private static int ModifierBit(int key)
        {
            if (key >= 0xA0 && key <= 0xA5) return 1 << (key - 0xA0);
            if (key == 0x5B || key == 0x5C) return 1 << (6 + key - 0x5B);
            return 0;
        }
        private static bool Modifier(int key) { return ModifierBit(key) != 0; }

        internal string KeyLabel(double now)
        {
            int primary = now < keyUntil || keys[keyPulse] ? keyPulse : 0;
            if (primary == 0 || Modifier(primary))
            {
                for (int i = 1; i < keys.Length && heldKeys != 0; i++)
                    if (keys[i] && !Modifier(i)) { primary = i; break; }
            }
            if (primary == 0 && heldKeys == 0) return "";
            string chord = "";
            if (ModifierActive(0xA2, now)) chord = "Ctrl";
            if (ModifierActive(0xA0, now)) chord = Append(chord, "Shift");
            if (ModifierActive(0xA4, now)) chord = Append(chord, "Alt");
            if (ModifierActive(0x5B, now)) chord = Append(chord, "Win");
            if (primary == 0 || Modifier(primary)) return chord;
            return Append(chord, KeyName(primary));
        }

        private bool ModifierActive(int left, double now) { return KeyLit(left, now) || KeyLit(left + 1, now); }
        private static string Append(string chord, string key) { return chord.Length == 0 ? key : chord + " + " + key; }

        internal string MouseLabel(double now)
        {
            switch (Wheel(now))
            {
                case 1: return "滚轮 ↑";
                case -1: return "滚轮 ↓";
                case 2: return "滚轮 →";
                case -2: return "滚轮 ←";
            }
            int button = now < buttonUntil || buttons[buttonPulse] ? buttonPulse : 0;
            for (int i = 1; button == 0 && i < buttons.Length && heldButtons != 0; i++)
                if (buttons[i]) button = i;
            switch (button)
            {
                case 1: return "左键";
                case 2: return "右键";
                case 4: return "中键";
                case 5: return "侧键 1";
                case 6: return "侧键 2";
                default: return "";
            }
        }

        private static string KeyName(int vk)
        {
            if ((vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9')) return ((char)vk).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60);
            switch (vk)
            {
                case 0x08: return "Backspace";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x13: return "Pause";
                case 0x14: return "Caps Lock";
                case 0x1B: return "Esc";
                case 0x20: return "Space";
                case 0x21: return "PgUp";
                case 0x22: return "PgDn";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "←";
                case 0x26: return "↑";
                case 0x27: return "→";
                case 0x28: return "↓";
                case 0x2C: return "PrtSc";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x5D: return "Menu";
                case 0x6A: return "Num *";
                case 0x6B: return "Num +";
                case 0x6C: return "Num ,";
                case 0x6D: return "Num -";
                case 0x6E: return "Num .";
                case 0x6F: return "Num /";
                case 0x90: return "Num Lock";
                case 0x91: return "Scroll Lock";
                case 0xBA: return ";";
                case 0xBB: return "=";
                case 0xBC: return ",";
                case 0xBD: return "-";
                case 0xBE: return ".";
                case 0xBF: return "/";
                case 0xC0: return ((char)96).ToString();
                case 0xDB: return "[";
                case 0xDC: case 0xE2: return "\\";
                case 0xDD: return "]";
                case 0xDE: return "'";
                case NumEnter: return "Num Enter";
            }
            return Enum.GetName(typeof(Keys), vk) ?? ("VK " + vk.ToString("X2"));
        }
    }
}
