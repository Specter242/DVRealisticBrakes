using UnityEngine;

namespace RealisticBrakes
{
 internal sealed class Notice : MonoBehaviour
    {
        private const float Offset = 96f;
        private const float Seconds = 4f;

        // The widest a notice runs before it wraps, of the screen's width, and the least it stays off the screen's foot.
        private const float Widest = 0.8f;
        private const float Foot = 20f;

        private static string text;
        private static bool progress;
        private static float shownAt = float.NegativeInfinity;
        private static float shownFor = Seconds;

        private GUIStyle style;

        // Test hooks for adapter checks running without Unity's native Time.time; null in game.
        internal static System.Action<string> ShowObserver;
        internal static System.Action<string> WarnObserver;

        /// <summary>Shows <paramref name="message"/> for <paramref name="seconds"/> s, unless the brake controls' text is off, and logs it.</summary>
        public static void Show(string message, float seconds = Seconds) =>
            Show(message, seconds, Main.Settings == null || Main.Settings.ShowValveText);

 public static void ShowPower(string message, float seconds = Seconds) =>
            Show(message, seconds, Main.Settings == null || Main.Settings.ShowPowerNotices);

        /// <summary>Shows <paramref name="message"/>, which may run over several lines, for <paramref name="seconds"/> s whatever the settings, and logs it: the player pressed a key to ask.</summary>
        public static void Answer(string message, float seconds) => Show(message, seconds, true);

        /// <summary>As <see cref="Answer"/>, for a message that changes as it goes: not logged, and held back while another notice stands.</summary>
        public static void Progress(string message, float seconds)
        {
            if (!progress && text != null && Time.time - shownAt <= shownFor)
                return;
            Display(message, seconds);
            progress = true;
        }

        private static void Show(string message, float seconds, bool shown)
        {
            Main.Mod?.Logger.Log(message);
            if (!shown)
                return;
            if (ShowObserver != null)
            {
                ShowObserver(message);
                return;
            }
            Display(message, seconds);
        }

        /// <summary>Shows <paramref name="message"/> for <paramref name="seconds"/> s whatever the settings, and logs it as a warning: a real problem.</summary>
        public static void Warn(string message, float seconds = Seconds)
        {
            Main.Mod?.Logger.Warning(message);
            if (WarnObserver != null)
            {
                WarnObserver(message);
                return;
            }
            Display(message, seconds);
        }

        private static void Display(string message, float seconds = Seconds)
        {
            text = message;
            progress = false;
            shownAt = Time.time;
            shownFor = seconds;
        }

        private void OnGUI()
        {
            if (text == null || Time.time - shownAt > shownFor)
                return;
            style = style ?? new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                wordWrap = true,
            };
            var width = Screen.width * Widest;
            var height = style.CalcHeight(new GUIContent(text), width);
            var top = Mathf.Min(Screen.height / 2f + Offset, Screen.height - Foot - height);
            var area = new Rect((Screen.width - width) / 2f, top, width, height);
            style.normal.textColor = Color.black;
            GUI.Label(new Rect(area.x + 1f, area.y + 1f, area.width, area.height), text, style);
            style.normal.textColor = new Color(1f, 0.85f, 0.5f);
            GUI.Label(area, text, style);
        }
    }

    /// <summary>
    /// Says, once each time a game is loaded, that the mod stands aside: a
    /// patch didn't fit the game (an update changed what it patches), so the
    /// game's own brake runs. The mod manager still lists the mod as loaded,
    /// and without this a player saw nothing but the stock brake.
    /// </summary>
    internal sealed class StandAsideWarning : MonoBehaviour
    {
        internal const string Message = "Realistic Brakes isn't running: it doesn't fit this version of the game, so the game's own brake runs. Look for an update.";

        // Into the loaded game, past its first frames.
        private const float Delay = 8f;
        private const float Shown = 12f;

        private bool inGame;
        private float due = float.PositiveInfinity;

        private void Update()
        {
            var now = PlayerManager.PlayerTransform != null;
            if (now && !inGame)
                due = Time.time + Delay;
            inGame = now;
            if (!now || Time.time < due)
                return;
            due = float.PositiveInfinity;
            Notice.Warn(Message, Shown);
        }
    }
}
