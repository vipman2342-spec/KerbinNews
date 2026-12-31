using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace KerbinNews
{
    static class Config
    {
        public static readonly string[] Keys = { "interviews", "news", "adverts", "letters", "signon", "destinations", "crew", "recaps" };
        public static readonly string[] Labels = { "Field interviews", "Kerbin news", "Adverts", "Fan letters", "Sign-on", "Destination reports", "Crew interviews", "Mission recaps" };
        static readonly Dictionary<string, bool> on = new Dictionary<string, bool>();
        public static float Minutes = 3.5f;

        static string Folder { get { return KSPUtil.ApplicationRootPath + "GameData/KerbinNews/"; } }

        public static bool On(string key) { bool v; return !on.TryGetValue(key, out v) || v; }
        public static void Set(string key, bool v) { on[key] = v; Save(); }

        public static void Load()
        {
            string path = Folder + "settings.txt";
            if (!File.Exists(path)) return;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] p = line.Split('=');
                if (p.Length != 2 || line.StartsWith("#")) continue;
                string key = p[0].Trim().ToLower(), value = p[1].Trim().ToLower();
                float f;
                if (key != "minutes") on[key] = value != "off";
                else if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out f))
                    Minutes = Mathf.Clamp(f, 1f, 10f);
            }
        }

        public static void Save()
        {
            var lines = new List<string> { "# KNN settings. Also set from the KNN button in game." };
            foreach (string k in Keys) lines.Add(k + "=" + (On(k) ? "on" : "off"));
            lines.Add("minutes=" + Minutes.ToString("0.0", CultureInfo.InvariantCulture));
            try { File.WriteAllLines(Folder + "settings.txt", lines.ToArray()); }
            catch (IOException e) { Debug.Log("[KerbinNews] settings not saved: " + e.Message); }
        }
    }

    class Trip
    {
        public readonly HashSet<string> Bodies = new HashSet<string>();
        public bool Damaged, LowFuel, Lost;
    }

    class Recap
    {
        public string Clip, Text;
        public readonly List<string> FollowUps = new List<string>();
    }

    // Lives for the whole game: remembers each flight, hears recoveries and owns the settings button.
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class Station : MonoBehaviour
    {
        internal static readonly Dictionary<System.Guid, Trip> Trips = new Dictionary<System.Guid, Trip>();
        internal static readonly List<Recap> Recaps = new List<Recap>();
        KSP.UI.Screens.ApplicationLauncherButton button;
        PopupDialog window;

        internal static Trip TripOf(System.Guid id)
        {
            Trip t;
            if (!Trips.TryGetValue(id, out t)) Trips[id] = t = new Trip();
            return t;
        }

        void Awake()
        {
            DontDestroyOnLoad(gameObject);
            Config.Load();
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onVesselRecovered.Add(OnRecovered);
        }


        void OnRecovered(ProtoVessel pv, bool quick)
        {
            Trip t;
            bool known = Trips.TryGetValue(pv.vesselID, out t);
            if (!known || pv.missionTime < 60) return;
            Trips.Remove(pv.vesselID);

            string key = "home";
            foreach (string body in new[] { "Eve", "Duna", "Minmus", "Mun" })
                if (t.Bodies.Contains(body)) { key = body.ToLower(); break; }
            if (key == "home" && t.Bodies.Count > 1) key = "other";

            int minutes = (int)(pv.missionTime / 60);
            var recap = new Recap { Clip = "recap_" + key };
            recap.Text = pv.vesselName + ": " + (minutes / 60) + " h " + (minutes % 60) + " min. Visited: "
                         + string.Join(", ", new List<string>(t.Bodies).ToArray()) + ".";
            if (t.Lost) recap.FollowUps.Add("follow_lost");
            else if (t.Damaged) recap.FollowUps.Add("follow_damage");
            else if (t.LowFuel) recap.FollowUps.Add("follow_fuel");
            Recaps.Add(recap);
        }

        void AddButton()
        {
            if (button != null) return;
            Texture2D icon = GameDatabase.Instance.GetTexture("KerbinNews/icon", false);
            button = KSP.UI.Screens.ApplicationLauncher.Instance.AddModApplication(
                Open, Close, null, null, null, null,
                KSP.UI.Screens.ApplicationLauncher.AppScenes.FLIGHT
                | KSP.UI.Screens.ApplicationLauncher.AppScenes.MAPVIEW
                | KSP.UI.Screens.ApplicationLauncher.AppScenes.SPACECENTER, icon);
        }

        void Open()
        {
            Close();
            var items = new List<DialogGUIBase>();
            items.Add(new DialogGUIBox("Reporters", -1f, 24f, null));
            Toggles(items, 0, 1, 5, 6);
            items.Add(new DialogGUIBox("Broadcasts", -1f, 24f, null));
            Toggles(items, 2, 3, 4, 7);
            items.Add(new DialogGUILabel(() => "Minutes between breaks: " + Config.Minutes.ToString("0.0")));
            items.Add(new DialogGUISlider(() => Config.Minutes, 1f, 10f, false, 250f, 20f,
                                          v => Config.Minutes = v));
            items.Add(new DialogGUIButton("Close", () => { Config.Save(); button.SetFalse(false); }, true));
            window = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("KNNSettings", "", "Kerbin News Network", HighLogic.UISkin,
                    new DialogGUIVerticalLayout(items.ToArray())),
                false, HighLogic.UISkin, false);
        }

        static void Toggles(List<DialogGUIBase> items, params int[] which)
        {
            foreach (int i in which)
            {
                string key = Config.Keys[i];
                items.Add(new DialogGUIToggle(Config.On(key), Config.Labels[i], v => Config.Set(key, v)));
            }
        }

        void Close()
        {
            if (window != null) window.Dismiss();
            window = null;
        }
    }

    // Plays KNN clips one after another, with subtitles, and stays quiet while Lonapse talks.
    public abstract class Speaker : MonoBehaviour
    {
        struct Item { public AudioClip Clip; public string Text; }
        readonly List<Item> queue = new List<Item>();
        static readonly Dictionary<string, string> subtitles = new Dictionary<string, string>();
        readonly List<AudioSource> lonapse = new List<AudioSource>();
        AudioSource voice;
        ScreenMessage shown;
        string subtitle;
        float nextScan, lastTalk, queuedAt;
        bool held, speaking;
        protected float QuietNeeded = 2f;

        protected bool Busy { get { return speaking || queue.Count > 0; } }

        protected virtual void Awake()
        {
            voice = gameObject.AddComponent<AudioSource>();
            voice.spatialBlend = 0f;
            lastTalk = Time.unscaledTime;
            string path = KSPUtil.ApplicationRootPath + "GameData/KerbinNews/Sounds/lines.txt";
            if (subtitles.Count > 0 || !File.Exists(path)) return;
            foreach (string line in File.ReadAllLines(path))
            {
                int bar = line.IndexOf('|');
                if (bar > 0) subtitles[line.Substring(0, bar).Trim()] = line.Substring(bar + 1);
            }
        }

        protected bool Say(string name, string kerbal = "", string recap = "")
        {
            AudioClip clip = GameDatabase.Instance.GetAudioClip("KerbinNews/Sounds/" + name);
            string text;
            if (clip == null || !subtitles.TryGetValue(name, out text))
            {
                Debug.Log("[KerbinNews] missing clip or subtitle: " + name);
                return false;
            }
            Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            if (v != null)
                text = text.Replace("{vessel}", v.GetDisplayName()).Replace("{body}", v.mainBody.bodyName);
            text = text.Replace("{kerbal}", kerbal).Replace("{recap}", recap);
            if (!Busy) queuedAt = Time.unscaledTime;
            queue.Add(new Item { Clip = clip, Text = text });
            return true;
        }

        protected void Silence()
        {
            queue.Clear();
            voice.Stop();
            speaking = held = false;
            HideSubtitle();
        }

        bool LonapseTalking()
        {
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 1f;
                lonapse.Clear();
                foreach (AudioSource a in FindObjectsOfType<AudioSource>())
                {
                    string n = a.gameObject.name;
                    if (n.StartsWith("Lonapse_crew") && n != "Lonapse_crewBed"
                        || n.StartsWith("Lonapse_center") || n == "Lonapse_control" || n == "Lonapse_callout")
                        lonapse.Add(a);
                }
            }
            foreach (AudioSource a in lonapse)
                if (a != null && a.isPlaying && a.volume > 0.01f) return true;
            return false;
        }

        // Call every frame. Returns true when KNN has nothing left to say.
        protected bool Speak()
        {
            if (HighLogic.LoadedSceneIsFlight && FlightDriver.Pause) return false;
            bool talking = LonapseTalking();
            if (talking) lastTalk = Time.unscaledTime;
            bool quiet = Time.unscaledTime - lastTalk >= QuietNeeded;

            if (held)
            {
                if (quiet) { held = false; voice.UnPause(); ShowSubtitle(); }
            }
            else if (speaking)
            {
                if (voice.isPlaying && talking) { held = true; voice.Pause(); HideSubtitle(); }
                else if (!voice.isPlaying) speaking = false;
            }
            else if (queue.Count > 0)
            {
                if (quiet)
                {
                    Item next = queue[0];
                    queue.RemoveAt(0);
                    voice.clip = next.Clip;
                    subtitle = next.Text;
                    voice.volume = GameSettings.VOICE_VOLUME;
                    voice.Play();
                    speaking = true;
                    queuedAt = Time.unscaledTime;
                    ShowSubtitle();
                    Debug.Log("[KerbinNews] playing " + next.Clip.name);
                }
                else if (Time.unscaledTime - queuedAt > 90f) queue.Clear();
            }
            return !Busy;
        }

        void ShowSubtitle()
        {
            HideSubtitle();
            float left = Mathf.Max(0f, voice.clip.length - voice.time);
            shown = ScreenMessages.PostScreenMessage(subtitle, left + 1.5f, ScreenMessageStyle.UPPER_CENTER);
        }

        void HideSubtitle()
        {
            if (shown != null) ScreenMessages.RemoveMessage(shown);
            shown = null;
        }
    }

    // Back at the Space Center: the recap, after Lonapse's debrief has had its say.
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public class RecapDesk : Speaker
    {
        float startAt;

        protected override void Awake()
        {
            base.Awake();
            QuietNeeded = 5f;
            startAt = Time.unscaledTime + 12f;
        }

        void Update()
        {
            if (Time.unscaledTime < startAt || !Speak() || Station.Recaps.Count == 0) return;
            Recap r = Station.Recaps[0];
            Station.Recaps.RemoveAt(0);
            if (!Config.On("recaps")) return;
            Say(r.Clip, "", r.Text);
            foreach (string f in r.FollowUps) Say(f);
        }
    }
}
