using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace KerbinNews
{
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class NewsDesk : Speaker
    {
        const float Gap = 30f;       // seconds between ordinary interviews
        const float PollEvery = 2f;
        float lastReport = -Gap, nextPoll = 5f;
        readonly HashSet<string> active = new HashSet<string>();
        System.Guid watched;
        const int Ads = 26, Letters = 26, News = 44, SignOns = 3, FieldIntros = 4, CrewTalks = 6;
        static readonly Dictionary<string, List<int>> bags = new Dictionary<string, List<int>>();
        const float KindGap = 300f;  // seconds before the same occasion is covered again
        readonly Dictionary<string, float> lastByKind = new Dictionary<string, float>();
        string answer;               // Mission Control reply waiting for the question to end
        float nextBreak = 90f, signOnAt;
        int segment;                 // 0 = news, 1 = advert, 2 = fan letter, 3 = crew interview

        void Start()
        {
            signOnAt = Time.time + 8f;
            nextBreak += Time.time;
            nextPoll += Time.time;
            GameEvents.onLaunch.Add(OnLaunch);
            GameEvents.onStageActivate.Add(OnStage);
            GameEvents.onVesselSituationChange.Add(OnSituation);
            GameEvents.onVesselSOIChanged.Add(OnSoi);
            GameEvents.onCrewOnEva.Add(OnEva);
            GameEvents.onCrewBoardVessel.Add(OnBoard);
            GameEvents.afterFlagPlanted.Add(OnFlag);
            GameEvents.onDockingComplete.Add(OnDock);
            GameEvents.onVesselsUndocking.Add(OnUndock);
            GameEvents.OnScienceRecieved.Add(OnScience);
            GameEvents.onCrash.Add(OnCrash);
            GameEvents.onCrashSplashdown.Add(OnCrash);
            GameEvents.onCrewKilled.Add(OnKilled);
        }

        void OnDestroy()
        {
            GameEvents.onLaunch.Remove(OnLaunch);
            GameEvents.onStageActivate.Remove(OnStage);
            GameEvents.onVesselSituationChange.Remove(OnSituation);
            GameEvents.onVesselSOIChanged.Remove(OnSoi);
            GameEvents.onCrewOnEva.Remove(OnEva);
            GameEvents.onCrewBoardVessel.Remove(OnBoard);
            GameEvents.afterFlagPlanted.Remove(OnFlag);
            GameEvents.onDockingComplete.Remove(OnDock);
            GameEvents.onVesselsUndocking.Remove(OnUndock);
            GameEvents.OnScienceRecieved.Remove(OnScience);
            GameEvents.onCrash.Remove(OnCrash);
            GameEvents.onCrashSplashdown.Remove(OnCrash);
            GameEvents.onCrewKilled.Remove(OnKilled);
        }

        void OnLaunch(EventReport r) { Report("liftoff"); }
        void OnEva(GameEvents.FromToAction<Part, Part> a) { Report("eva"); }
        void OnBoard(GameEvents.FromToAction<Part, Part> a) { Report("board"); }
        void OnFlag(FlagSite flag) { Report("flag"); }
        void OnDock(GameEvents.FromToAction<Part, Part> a) { Report("dock"); }
        void OnUndock(Vessel a, Vessel b) { Report("undock"); }
        void OnScience(float amount, ScienceSubject subject, ProtoVessel source, bool reverse) { Report("science"); }
        void OnCrash(EventReport r)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || r.origin == null || r.origin.vessel != v) return;
            Station.TripOf(v.id).Damaged = true;
            Report("crash", true);
        }
        void OnKilled(EventReport r)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null) Station.TripOf(v.id).Lost = true;
            Report("lost", true);
        }

        void OnStage(int stage)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null && v.situation != Vessel.Situations.PRELAUNCH) Report("staging");
        }

        void OnSoi(GameEvents.HostedFromToAction<Vessel, CelestialBody> change)
        {
            if (change.host != FlightGlobals.ActiveVessel) return;
            Station.TripOf(change.host.id).Bodies.Add(change.to.bodyName);
            if (!Destination(change.to.bodyName, "soi")) Report("soi");
        }

        void OnSituation(GameEvents.HostedFromToAction<Vessel, Vessel.Situations> change)
        {
            Vessel v = change.host;
            if (v == null || v != FlightGlobals.ActiveVessel || v.isEVA) return;

            bool wasFlying = change.from == Vessel.Situations.FLYING
                          || change.from == Vessel.Situations.SUB_ORBITAL;

            if (change.to == Vessel.Situations.ORBITING && wasFlying) Report("orbit");
            else if (change.to == Vessel.Situations.ESCAPING) Report("escape");
            else if (wasFlying && change.to == Vessel.Situations.SPLASHED) Report("splash");
            else if (wasFlying && change.to == Vessel.Situations.LANDED)
                {
                if (v.mainBody.isHomeWorld) Report("home");
                else if (!Destination(v.mainBody.bodyName, "land")) Report("landed_away");
            }
        }

        // Things KSP has no event for: checked every few seconds.
        void Update()
        {
            if (Speak() && answer != null)
            {
                bool ok = LonapseWrapper.Trigger(answer, null, null);
                Debug.Log("[KerbinNews] " + answer + " accepted=" + ok);
                answer = null;
                lastReport = Time.time;
            }
            if (signOnAt > 0f && Time.time >= signOnAt)
            {
                signOnAt = 0f;
                if (Config.On("signon") && !Talking) Say("signon" + Next("signon", SignOns));
            }
            if (Time.time < nextPoll) return;
            nextPoll = Time.time + PollEvery;
            CommercialBreak();
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !v.loaded) return;

            // On a new vessel, note what is already true without reporting it.
            bool fresh = v.id != watched;
            Station.TripOf(v.id).Bodies.Add(v.mainBody.bodyName);
            if (fresh) { watched = v.id; active.Clear(); }

            bool air = v.mainBody.atmosphere && v.altitude < v.mainBody.atmosphereDepth;
            bool flying = !v.LandedOrSplashed;

            Watch("space", v.mainBody.atmosphere && !air && flying, fresh);
            Watch("reentry", air && flying && v.verticalSpeed < -50 && v.srfSpeed > 1500, fresh);
            Watch("sound", air && flying && v.srfSpeed > 345, fresh);
            Watch("high_g", v.geeForce > 6, fresh);
            Watch("rover", v.Landed && !v.isEVA && v.srfSpeed > 30, fresh);
            bool early = flying && v.missionTime > 45 && v.missionTime < 600;
            Watch("big_crew", early && v.GetCrewCount() >= 5, fresh);
            Watch("big_rocket", early && v.GetTotalMass() > 200, fresh);
            Watch("long_mission", v.missionTime > 86400, fresh);
            Watch("mountain", v.Landed && !v.isEVA && v.mainBody.isHomeWorld && v.altitude > 3000, fresh);
            Watch("chute", flying && ChuteOpen(v), fresh);

            PartResourceDefinition fuel = PartResourceLibrary.Instance.GetDefinition("LiquidFuel");
            if (fuel != null)
            {
                bool dry = flying && Low(v, fuel.id);
                if (dry && !fresh) Station.TripOf(v.id).LowFuel = true;
                Watch("low_fuel", dry, fresh);
            }
            Watch("low_power", Low(v, PartResourceLibrary.ElectricityHashcode), fresh);
        }

        // News, an advert, a fan letter or a crew interview, taking turns, in calm moments.
        void CommercialBreak()
        {
            if (Time.time < nextBreak || Talking || Time.time - lastReport < Gap) return;
            Vessel v = FlightGlobals.ActiveVessel;
            bool calm = v != null && v.geeForce < 2
                        && (v.LandedOrSplashed || v.situation == Vessel.Situations.ORBITING);
            if (!calm) return;
            for (int tries = 0; tries < 4; tries++)
            {
                int now = segment;
                segment = (segment + 1) % 4;
                if (now == 0 && Config.On("news")) Say("news" + Next("news", News));
                else if (now == 1 && Config.On("adverts")) Say("ad" + Next("ad", Ads));
                else if (now == 2 && Config.On("letters")) Say("letter" + Next("letter", Letters));
                else if (now == 3 && Config.On("crew") && v.GetCrewCount() > 0)
                {
                    var crew = v.GetVesselCrew();
                    string name = crew[Random.Range(0, crew.Count)].name;
                    int n = Next("crew", CrewTalks);
                    Say("crewq" + n, name);
                    Say("crewa" + n, name);
                }
                else continue;
                break;
            }
            nextBreak = Time.time + Config.Minutes * 60f * Random.Range(0.75f, 1.25f);
        }

        // A special report for the Mun, Minmus, Duna or Eve. False if there is none to give.
        bool Destination(string body, string kind)
        {
            if (!Config.On("destinations") || Talking) return false;
            if (body != "Mun" && body != "Minmus" && body != "Duna" && body != "Eve") return false;
            string name = "body_" + body.ToLower() + "_" + kind;
            float last;
            if (lastByKind.TryGetValue(name, out last) && Time.time - last < KindGap) return false;
            if (!Say(name)) return false;
            lastReport = lastByKind[name] = Time.time;
            return true;
        }

        // Reports when a condition starts, not for as long as it lasts.
        void Watch(string id, bool now, bool fresh)
        {
            if (!now) { active.Remove(id); return; }
            if (!active.Contains(id) && (fresh || Report(id))) active.Add(id);
        }

        static bool Low(Vessel v, int resource)
        {
            double amount, max;
            v.GetConnectedResourceTotals(resource, out amount, out max);
            return max > 0 && amount / max < 0.1;
        }

        static bool ChuteOpen(Vessel v)
        {
            foreach (ModuleParachute p in v.FindPartModulesImplementing<ModuleParachute>())
                if (p.deploymentState == ModuleParachute.deploymentStates.DEPLOYED) return true;
            return false;
        }

        bool Talking { get { return Busy || answer != null; } }

        // Finn asks first. Mission Control then answers through Lonapse.
        bool Report(string id, bool urgent = false)
        {
            if (!Config.On("interviews") || !LonapseWrapper.Available) return false;
            if (!urgent && (Talking || Time.time - lastReport < Gap)) return false;
            float last;
            if (lastByKind.TryGetValue(id, out last) && Time.time - last < KindGap) return false;
            if (urgent) { Silence(); answer = null; }
            else if (Random.value < 0.4f) Say("field" + Next("field", FieldIntros));
            string talk = id + Random.Range(1, 3);
            if (!Say(talk)) return false;
            lastReport = lastByKind[id] = Time.time;
            answer = "knn." + talk + "a";
            return true;
        }

        // Draws numbers 1 to count in random order, with no repeat until all are used.
        static int Next(string kind, int count)
        {
            List<int> bag;
            if (!bags.TryGetValue(kind, out bag)) bags[kind] = bag = new List<int>();
            if (bag.Count == 0)
                for (int i = 1; i <= count; i++) bag.Add(i);
            int at = Random.Range(0, bag.Count);
            int n = bag[at];
            bag.RemoveAt(at);
            return n;
        }
    }
}
