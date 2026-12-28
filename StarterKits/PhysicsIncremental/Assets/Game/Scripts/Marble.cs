using System;
using AIGameStudio.Foundation;
using UnityEngine;

namespace Game
{
    [RequireComponent(typeof(Rigidbody2D), typeof(CircleCollider2D), typeof(SpriteRenderer))]
    public sealed class Marble : MonoBehaviour, IPooled
    {
        private Rigidbody2D _body;
        private float _age;

        public bool Golden { get; private set; }
        public event Action<Marble, Peg> HitPeg;
        public event Action<Marble, Bin> Finished;

        private Rigidbody2D Body => _body != null ? _body : _body = GetComponent<Rigidbody2D>();

        public void Launch(bool golden, float push)
        {
            Golden = golden;
            GetComponent<SpriteRenderer>().color = golden ? new Color(1, 0.82f, 0.2f) : new Color(0.6f, 0.85f, 1);
            Body.linearVelocity = new Vector2(push, 0);
        }

        public void OnTaken() { _age = 0; }
        public void OnReturned() { Body.linearVelocity = Vector2.zero; Body.angularVelocity = 0; }

        private void OnCollisionEnter2D(Collision2D c) { if (c.collider.TryGetComponent<Peg>(out var p)) { p.Light(); HitPeg?.Invoke(this, p); } }
        private void OnTriggerEnter2D(Collider2D c) { if (c.TryGetComponent<Bin>(out var b)) Finished?.Invoke(this, b); }
        // A marble that comes to rest on a peg would stay for ever.
        private void FixedUpdate() { if ((_age += Time.fixedDeltaTime) > 20) Finished?.Invoke(this, null); }
    }
}
