using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace BHTest
{
    // A keyboard and a mouse that exist only inside the game. The PC's own are switched off for it.
    public static class Pad
    {
        static Keyboard keys;
        static Mouse mouse;
        static readonly HashSet<Key> down = new HashSet<Key>();
        static bool left, right;
        static Vector2 at;

        public static void Init()
        {
            if (keys != null) return;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            keys = InputSystem.AddDevice<Keyboard>("TestKeyboard");
            mouse = InputSystem.AddDevice<Mouse>("TestMouse");
            foreach (InputDevice d in InputSystem.devices) Off(d);
            InputSystem.onDeviceChange += delegate(InputDevice d, InputDeviceChange c) { if (c == InputDeviceChange.Added || c == InputDeviceChange.Enabled) Off(d); };
            keys.MakeCurrent(); mouse.MakeCurrent();
            at = new Vector2(Screen.width / 2, Screen.height / 2);
        }

        static void Off(InputDevice d) { if (d != keys && d != mouse && d.enabled) InputSystem.DisableDevice(d); }

        public static void Press(Key k, bool on) { if (on) down.Add(k); else down.Remove(k); SendKeys(); }
        public static void Left(bool on) { left = on; SendMouse(Vector2.zero, 0f); }
        public static void Right(bool on) { right = on; SendMouse(Vector2.zero, 0f); }
        public static void Turn(Vector2 by) { SendMouse(by, 0f); }
        public static void Wheel(float y) { SendMouse(Vector2.zero, y); }
        public static void Point(Vector2 to) { at = to; SendMouse(Vector2.zero, 0f); }
        public static bool LeftDown { get { return left; } }

        public static void Release() { down.Clear(); left = right = false; if (keys == null) return; SendKeys(); SendMouse(Vector2.zero, 0f); }

        static void SendKeys()
        {
            KeyboardState s = new KeyboardState();
            foreach (Key k in down) s.Set(k, true);
            InputSystem.QueueStateEvent(keys, s);
        }

        static void SendMouse(Vector2 delta, float wheel)
        {
            MouseState s = new MouseState();
            s.position = at; s.delta = delta; s.scroll = new Vector2(0f, wheel);
            s = s.WithButton(MouseButton.Left, left).WithButton(MouseButton.Right, right);
            InputSystem.QueueStateEvent(mouse, s);
        }
    }
}
