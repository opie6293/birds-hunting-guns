using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport;
using UnityEngine;

namespace BHTest
{
    // Keeps the run inside the sandbox: saves, settings, sound, mouse, screen mode, microphone, network.
    public static class Redirect
    {
        static string data, prefsFile;
        static readonly SortedDictionary<string, object> prefs = new SortedDictionary<string, object>(StringComparer.Ordinal);
        static CursorLockMode locked = CursorLockMode.None;
        static bool visible = true;
        public static readonly List<string> Blocked = new List<string>();

        public static void Install(Harmony h, string folder)
        {
            data = folder;
            prefsFile = Path.Combine(folder, "prefs.txt");
            Seed();
            Type me = typeof(Redirect);
            Put(h, AccessTools.PropertyGetter(typeof(Application), "persistentDataPath"), "DataPath");
            Put(h, AccessTools.Method(typeof(Application), "OpenURL"), "Skip");
            Type p = typeof(PlayerPrefs);
            Put(h, AccessTools.Method(p, "SetInt"), "SetInt");
            Put(h, AccessTools.Method(p, "SetFloat"), "SetFloat");
            Put(h, AccessTools.Method(p, "SetString"), "SetString");
            Put(h, AccessTools.Method(p, "GetInt", new Type[] { typeof(string), typeof(int) }), "GetInt");
            Put(h, AccessTools.Method(p, "GetFloat", new Type[] { typeof(string), typeof(float) }), "GetFloat");
            Put(h, AccessTools.Method(p, "GetString", new Type[] { typeof(string), typeof(string) }), "GetString");
            Put(h, AccessTools.Method(p, "HasKey"), "HasKey");
            Put(h, AccessTools.Method(p, "DeleteKey"), "DeleteKey");
            Put(h, AccessTools.Method(p, "DeleteAll"), "DeleteAll");
            Put(h, AccessTools.Method(p, "Save"), "Save");
            foreach (MethodInfo m in typeof(Screen).GetMethods(BindingFlags.Static | BindingFlags.Public))
                if (m.Name == "SetResolution" || m.Name == "set_fullScreen" || m.Name == "set_fullScreenMode" || m.Name == "MoveMainWindowTo" || m.Name == "set_brightness") Put(h, m, "Skip");
            Put(h, AccessTools.PropertySetter(typeof(Cursor), "lockState"), "SetLock");
            Put(h, AccessTools.PropertyGetter(typeof(Cursor), "lockState"), "GetLock");
            Put(h, AccessTools.PropertySetter(typeof(Cursor), "visible"), "SetVisible");
            Put(h, AccessTools.PropertyGetter(typeof(Cursor), "visible"), "GetVisible");
            Put(h, AccessTools.PropertySetter(typeof(AudioListener), "volume"), "Mute");
            AudioListener.volume = 0f;
            Put(h, AccessTools.PropertyGetter(typeof(Microphone), "devices"), "NoDevices");
            Put(h, AccessTools.Method(typeof(Microphone), "Start"), "NoClip");
            foreach (string s in new string[] { "HostSteam", "JoinSteam", "HostOnline", "JoinOnline" }) Put(h, AccessTools.Method(typeof(NetSession), s), "NoNetwork");
            // two copies may meet on this PC (see host and join), and no copy can reach any other
            Type t = typeof(UnityTransport);
            Put(h, AccessTools.Method(t, "ServerBindAndListen"), "OnlyHere");
            Put(h, AccessTools.Method(t, "Connect", new Type[] { typeof(NetworkEndpoint) }), "FromHere");
            Put(h, AccessTools.Method(t, "StartClient"), "NotRelayed");
            Put(h, AccessTools.Method(t, "StartServer"), "NotRelayed");
            Check();
        }

        static void OnlyHere(NetworkEndpoint __0) { if (!Meets || !__0.IsLoopback) throw new Exception("a test copy must not listen at " + __0); }
        static void FromHere(NetworkEndpoint __0, ref NetworkDriver ___m_Driver)
        {
            if (!Meets || !__0.IsLoopback) throw new Exception("a test copy must not connect to " + __0);
            if (___m_Driver.Bind(NetworkEndpoint.LoopbackIpv4) != 0) throw new Exception("no address on this PC");
        }
        static void NotRelayed(UnityTransport __instance) { if (!Meets || __instance.Protocol != UnityTransport.ProtocolType.UnityTransport) throw new Exception("a test copy must not go online"); }
        static bool Meets { get { return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BHTEST_SHARED")); } }

        static void Put(Harmony h, MethodBase target, string mine)
        {
            if (target == null) throw new MissingMethodException("the harness cannot find what " + mine + " should replace");
            h.Patch(target, new HarmonyMethod(typeof(Redirect).GetMethod(mine, BindingFlags.Static | BindingFlags.NonPublic)));
        }

        // Written and read back through the game's own calls. What does not come back from our own list would have gone to the registry.
        static void Check()
        {
            PlayerPrefs.SetInt("bhtest.int", 7); PlayerPrefs.SetFloat("bhtest.float", 1.5f); PlayerPrefs.SetString("bhtest.text", "x"); PlayerPrefs.Save();
            if (prefs.Count < 3 || !prefs.ContainsKey("bhtest.int") || PlayerPrefs.GetInt("bhtest.int") != 7 || PlayerPrefs.GetFloat("bhtest.float") != 1.5f || PlayerPrefs.GetString("bhtest.text") != "x" || !PlayerPrefs.HasKey("bhtest.int")) throw new Exception("PlayerPrefs are not redirected");
            PlayerPrefs.DeleteKey("bhtest.int"); PlayerPrefs.DeleteKey("bhtest.float"); PlayerPrefs.DeleteKey("bhtest.text");
            if (PlayerPrefs.HasKey("bhtest.int")) throw new Exception("PlayerPrefs are not redirected");
            if (Application.persistentDataPath != data) throw new Exception("the save folder is not redirected: " + Application.persistentDataPath);
            if (Application.companyName != "BHSandbox") throw new Exception("the company name is " + Application.companyName);
            if (AudioListener.volume != 0f) throw new Exception("the sound is not off");
        }

        static void Seed()
        {
            // lessons and the intro would stand in front of everything
            foreach (string k in new string[] { "settings.displayReset.v1", "menu.introSeen", "hunt.meteorLessonSeen", "hunt.eagleLessonSeen", "hunt.foxLessonSeen" }) prefs[k] = 1;
            foreach (string k in new string[] { "Shells", "Speed", "Stamina", "Choke", "DuckCall", "DogSpeed", "DogSwim", "Reload", "Labrador", "Saluki", "Pointer", "Seller", "Thief" }) prefs["hunt.lesson." + k] = 1;
            prefs["settings.playerName"] = "Tester";          // without Steam the game makes up another name each time
        }

        static bool DataPath(ref string __result) { __result = data; return false; }
        static bool Skip() { return false; }
        static bool NoNetwork(MethodBase __originalMethod) { Blocked.Add(__originalMethod.Name); return false; }
        static bool SetInt(string __0, int __1) { prefs[__0] = __1; return false; }
        static bool SetFloat(string __0, float __1) { prefs[__0] = __1; return false; }
        static bool SetString(string __0, string __1) { prefs[__0] = __1; return false; }
        static bool GetInt(string __0, int __1, ref int __result) { object o; __result = prefs.TryGetValue(__0, out o) && o is int ? (int)o : __1; return false; }
        static bool GetFloat(string __0, float __1, ref float __result) { object o; __result = prefs.TryGetValue(__0, out o) && o is float ? (float)o : __1; return false; }
        static bool GetString(string __0, string __1, ref string __result) { object o; __result = prefs.TryGetValue(__0, out o) && o is string ? (string)o : __1; return false; }
        static bool HasKey(string __0, ref bool __result) { __result = prefs.ContainsKey(__0); return false; }
        static bool DeleteKey(string __0) { prefs.Remove(__0); return false; }
        static bool DeleteAll() { prefs.Clear(); return false; }
        static bool Save()
        {
            StringBuilder b = new StringBuilder();
            foreach (KeyValuePair<string, object> k in prefs) b.Append(k.Key).Append(" = ").AppendLine(Convert.ToString(k.Value, CultureInfo.InvariantCulture));
            File.WriteAllText(prefsFile, b.ToString());
            return false;
        }
        static bool SetLock(CursorLockMode __0) { locked = __0; return false; }
        static bool GetLock(ref CursorLockMode __result) { __result = locked; return false; }
        static bool SetVisible(bool __0) { visible = __0; return false; }
        static bool GetVisible(ref bool __result) { __result = visible; return false; }
        static void Mute(ref float __0) { __0 = 0f; }
        static bool NoDevices(ref string[] __result) { __result = new string[0]; return false; }
        static bool NoClip(ref AudioClip __result) { __result = null; return false; }
    }
}
