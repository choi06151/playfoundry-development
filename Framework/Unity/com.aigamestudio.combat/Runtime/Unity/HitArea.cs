using System;
using System.Collections.Generic;
using UnityEngine;

namespace AIGameStudio.Combat
{
    /// <summary>
    /// Finds damageable targets in a circle or sphere without allocating. One swing hits a target once, however many colliders it has.
    /// Call <see cref="Begin"/> when the swing starts and Sweep2D / Sweep3D in each physics step while it is active.
    /// </summary>
    [Serializable]
    public sealed class HitArea
    {
        public float Radius = 1;
        public LayerMask Layers = ~0;
        public int Team;

        private static readonly Collider2D[] Found2D = new Collider2D[64];
        private static readonly Collider[] Found3D = new Collider[64];
        private readonly HashSet<Damageable> _done = new HashSet<Damageable>();

        public void Begin() => _done.Clear();

        public int Sweep2D(Vector2 center, Func<Damageable, Hit> makeHit, Action<Damageable, HitResult> landed = null)
        {
            var filter = new ContactFilter2D { useTriggers = true };
            filter.SetLayerMask(Layers);
            int n = Physics2D.OverlapCircle(center, Radius, filter, Found2D), hits = 0;
            for (int i = 0; i < n; i++) hits += Try(Found2D[i].GetComponentInParent<Damageable>(), makeHit, landed);
            return hits;
        }

        public int Sweep3D(Vector3 center, Func<Damageable, Hit> makeHit, Action<Damageable, HitResult> landed = null)
        {
            int n = Physics.OverlapSphereNonAlloc(center, Radius, Found3D, Layers, QueryTriggerInteraction.Collide), hits = 0;
            for (int i = 0; i < n; i++) hits += Try(Found3D[i].GetComponentInParent<Damageable>(), makeHit, landed);
            return hits;
        }

        private int Try(Damageable d, Func<Damageable, Hit> makeHit, Action<Damageable, HitResult> landed)
        {
            if (d == null || d.Team == Team || !_done.Add(d)) return 0;
            var r = d.Take(makeHit(d), Team);
            if (!r.Landed && r.Outcome != HitOutcome.Blocked) return 0;
            landed?.Invoke(d, r);
            return 1;
        }
    }
}
