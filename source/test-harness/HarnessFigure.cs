using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace BHTest
{
    // Another hunter's figure without another hunter: to see what he would look like with a gun in his hands.
    public partial class Steps
    {
        // figure Bob 13 Ready 10 front:4 90 Finish=gold,Sight=dot : gun 13, held ready, 10 degrees up, 4 m ahead, turned 90 degrees to the player.
        // Holds: Low Ready Aim Run Reload. "empty" as last word: nothing in the gun.
        IEnumerator Figure()
        {
            string name = a[1];
            int gun = int.Parse(a[2]);
            GameObject old = GameObject.Find(name);
            RemoteHunterAvatar f = old != null ? old.GetComponent<RemoteHunterAvatar>() : null;
            if (f == null)
            {
                PlayerDeath d = UnityEngine.Object.FindFirstObjectByType<PlayerDeath>(FindObjectsInactive.Include);
                if (d == null) throw Fail("no hunter here whose figure could be used");
                f = UnityEngine.Object.Instantiate(d.BodyPrefab);
                f.name = name;
                f.Show("", Color.clear);
            }
            if (a.Length > 5) f.transform.SetPositionAndRotation(Place(a[5]), Quaternion.Euler(0f, Look.transform.eulerAngles.y + Num(6, 90f), 0f));
            f.ShowGun(gun % 8);
            if (gun >= 8)
            {
                MethodInfo m = AccessTools.Method(Kind("HuntGuns.Carried"), "Put", new Type[] { typeof(RemoteHunterAvatar), typeof(int), typeof(string), typeof(bool) });
                if (m == null) throw Fail("this build of the mod cannot do that");
                m.Invoke(null, new object[] { f, gun, Arg(7, ""), Arg(8, "") != "empty" });
            }
            f.Hold = (HunterGunPose.Hold)Enum.Parse(typeof(HunterGunPose.Hold), Arg(3, "Ready"));
            f.AimPitch = Num(4, 0f);
            yield return Wait(1.2f);
            Note = name + " holds " + gun;
        }

        // figuredata Bob, or friend : sizes and places of everything in his hands, into figure.txt
        void FigureData()
        {
            RemoteHunterAvatar f = a[1] == "friend" ? Other.Avatar : GameObject.Find(a[1]).GetComponent<RemoteHunterAvatar>();
            StringBuilder b = new StringBuilder();
            HunterGunPose p = (HunterGunPose)Get(f, "pose");
            foreach (FieldInfo i in typeof(HunterGunPose).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                if (i.FieldType == typeof(float) || i.FieldType == typeof(Vector3) || i.FieldType == typeof(bool)) { object v = i.GetValue(p); b.AppendLine(i.Name + " " + (v is Vector3 ? ((Vector3)v).ToString("F4") : v)); }
            GameObject[] guns = (GameObject[])Get(f, "gunModels");
            Vector3[] at = (Vector3[])Get(f, "muzzlePositions");
            Transform muzzle = (Transform)Get(f, "muzzle");
            b.AppendLine("muzzle under " + muzzle.parent.name + " at " + muzzle.localPosition.ToString("F4"));
            Tree(b, p.Gun, 0, 3);
            for (int k = 0; k < guns.Length; k++)
            {
                if (guns[k] == null) { b.AppendLine("== " + k + " none"); continue; }
                b.AppendLine("== " + k + " " + guns[k].name + ", muzzle " + (k < at.Length ? at[k].ToString("F4") : "-"));
                bool was = guns[k].activeSelf;
                guns[k].SetActive(true);
                Tree(b, guns[k].transform, 1, 4);
                guns[k].SetActive(was);
            }
            File.WriteAllText(Path.Combine(h.Dir, "figure.txt"), b.ToString());
        }

        static void Tree(StringBuilder b, Transform t, int deep, int most)
        {
            b.Append(new string(' ', 2 * deep) + t.name + " layer " + t.gameObject.layer + " at " + t.localPosition.ToString("F4") + " turned " + t.localEulerAngles.ToString("F1") + " size " + t.localScale.ToString("F4") + " world size " + t.lossyScale.ToString("F4"));
            GunHandle g = t.GetComponent<GunHandle>();
            if (g != null) b.Append(" HANDLE grip " + g.grip.ToString("F4") + " r " + g.gripRadius + " fore " + g.foreEnd.ToString("F4") + " r " + g.foreEndRadius);
            MeshFilter m = t.GetComponent<MeshFilter>();
            Renderer r = t.GetComponent<Renderer>();
            if (m != null && m.sharedMesh != null) b.Append(" MESH " + m.sharedMesh.name + " " + m.sharedMesh.vertexCount + " from " + m.sharedMesh.bounds.min.ToString("F4") + " to " + m.sharedMesh.bounds.max.ToString("F4"));
            if (r != null) b.Append(" shadow " + r.shadowCastingMode + " probes " + r.lightProbeUsage + " mask " + r.renderingLayerMask + " mat " + string.Join(",", Array.ConvertAll(r.sharedMaterials, delegate(Material x) { return x == null ? "none" : x.name + "(" + x.shader.name + ")"; })));
            b.AppendLine();
            if (deep < most) foreach (Transform c in t) Tree(b, c, deep + 1, most);
        }
    }
}
