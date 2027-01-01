using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // The clays in the air on the training range. The game keeps them to itself, so bullets, rockets and blasts ask here.
    static class RangeClays
    {
        public struct Disc
        {
            public object Clay;
            public Vector3 Was, At, Speed;       // where it was before this frame, where it is now
            public float Radius;                 // the game's own hit radius
        }

        static FieldInfo list, at, was, speed, broken, landed, live, scale, radius;
        static readonly List<Disc> none = new List<Disc>(), found = new List<Disc>();
        static bool tried, ready;

        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        static bool Ready
        {
            get
            {
                if (tried) return ready;
                tried = true;
                try
                {
                    Type range = typeof(TrainingRange), clay = Need(AccessTools.Inner(range, "Clay"), "TrainingRange.Clay");
                    list = Need(AccessTools.Field(range, "clays"), "TrainingRange.clays");
                    radius = Need(AccessTools.Field(range, "hitRadius"), "TrainingRange.hitRadius");
                    at = Need(AccessTools.Field(clay, "position"), "TrainingRange.Clay.position");
                    was = Need(AccessTools.Field(clay, "previous"), "TrainingRange.Clay.previous");
                    speed = Need(AccessTools.Field(clay, "velocity"), "TrainingRange.Clay.velocity");
                    broken = Need(AccessTools.Field(clay, "broken"), "TrainingRange.Clay.broken");
                    landed = Need(AccessTools.Field(clay, "landed"), "TrainingRange.Clay.landed");
                    live = Need(AccessTools.Field(clay, "live"), "TrainingRange.Clay.live");
                    scale = Need(AccessTools.Field(clay, "scale"), "TrainingRange.Clay.scale");
                    ready = true;
                }
                catch (Exception e) { Plugin.Once("the clays of the training range", e); }
                return ready;
            }
        }

        // The list is the same one every time: read it before asking again.
        public static List<Disc> Flying()
        {
            TrainingRange range = TrainingRange.Active ? TrainingRange.Instance : null;
            if (range == null || !Ready) return none;
            found.Clear();
            IList all = (IList)list.GetValue(range);
            if (all.Count == 0) return found;
            float wide = (float)radius.GetValue(range);
            for (int i = 0; i < all.Count; i++)
            {
                object c = all[i];
                if ((bool)broken.GetValue(c) || (bool)landed.GetValue(c) || !(bool)live.GetValue(c)) continue;
                Disc d = new Disc();
                d.Clay = c; d.Was = (Vector3)was.GetValue(c); d.At = (Vector3)at.GetValue(c); d.Speed = (Vector3)speed.GetValue(c);
                d.Radius = wide * (float)scale.GetValue(c);
                found.Add(d);
            }
            return found;
        }
    }
}
