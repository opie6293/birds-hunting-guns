using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace HuntGuns
{
    // Models that are not guns: props/<id>/<id>.gun with its pictures, the same format as a gun's. Metres, +Y up, +Z forward;
    // things that stand have their origin on the ground below their middle, things that fly or are thrown in their middle.
    public static class PropModel
    {
        public static string Root;
        static readonly Dictionary<string, GunModel> loaded = new Dictionary<string, GunModel>();

        // null when the model is not there: the caller leaves the thing out
        public static GunModel Load(string id)
        {
            GunModel m;
            if (loaded.TryGetValue(id, out m)) return m;
            try
            {
                string folder = Path.Combine(Root, id);
                if (File.Exists(Path.Combine(folder, id + ".gun"))) m = GunModel.Load(folder, id + ".gun", id);
                else Plugin.Log.LogWarning("no model for " + id);
            }
            catch (Exception e) { Plugin.Once("model " + id, e); }
            loaded[id] = m;
            return m;
        }

        // the game's own gun material, so that light, fog and shadows behave the same; null before the guns are made
        public static Material Like
        {
            get
            {
                foreach (GunVisual v in Cards.All) if (v != null && v.Material != null) return v.Material;
                return null;
            }
        }

        // One object with a child for every part, each turning about its own pivot and named like the part.
        public static GameObject Make(string id, Transform parent, int layer)
        {
            GunModel m = Load(id);
            Material like = Like;
            if (m == null || like == null) return null;
            GameObject go = new GameObject("Prop_" + id);
            go.layer = layer;
            go.transform.SetParent(parent, false);
            foreach (GunPart p in m.Parts)
            {
                GameObject part = new GameObject(p.Name);
                part.layer = layer;
                part.transform.SetParent(go.transform, false);
                part.transform.localPosition = p.Pivot;
                part.AddComponent<MeshFilter>().sharedMesh = p.Mesh;
                Material[] own = new Material[p.MaterialIds.Length];
                for (int i = 0; i < own.Length; i++) own[i] = m.MaterialFor(p.MaterialIds[i], like);
                part.AddComponent<MeshRenderer>().sharedMaterials = own;
            }
            return go;
        }
    }
}
