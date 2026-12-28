using AIGameStudio.Combat;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    /// <summary>Placeholder visuals: a laser line, an enemy that shrinks when hit. Reads the session and never changes it.</summary>
    public sealed class IncrementalView : MonoBehaviour
    {
        [SerializeField] private IncrementalGame game;
        [SerializeField] private Transform muzzle;
        [SerializeField] private Transform enemy;
        [SerializeField] private HitFlash enemyFlash;
        [SerializeField] private LineRenderer beam;
        [SerializeField] private SpriteRenderer enemyBody;
        [SerializeField] private Color normalColor = new Color(0.9f, 0.45f, 0.3f), bossColor = new Color(0.75f, 0.25f, 0.85f);

        private float _beam, _punch;
        private Vector3 _home;
        private IncrementalSession _s;

        private void Start()
        {
            _s = game.Session;
            if (GameSignals.HasScreens)
            {   // the scene leaves room for the built-in HUD at the right; delivered screens frame the middle and cover the bottom
                muzzle.parent.position = new Vector3(0, -1.6f, 0);
                enemy.position = new Vector3(0, 1.5f, 0);
            }
            _home = enemy.position;
            beam.positionCount = 2;
            beam.enabled = false;
            _s.Pulsed += OnPulse;
            _s.EnemySpawned += OnSpawn;
            OnSpawn();
        }

        private void OnDestroy()
        {
            if (_s == null) return;
            _s.Pulsed -= OnPulse;
            _s.EnemySpawned -= OnSpawn;
        }

        private void OnSpawn()
        {
            enemyBody.color = _s.IsBoss ? bossColor : normalColor;
            _punch = -0.3f;
        }

        private void OnPulse(AIGameStudio.Progression.BigNum damage, bool critical)
        {
            _beam = critical ? 0.12f : 0.06f;
            _punch = critical ? 0.25f : 0.12f;
            if (enemyFlash != null) enemyFlash.Flash();
        }

        private void Update()
        {
            _beam -= Time.deltaTime;
            _punch = Mathf.MoveTowards(_punch, 0, Time.deltaTime * 2);
            enemy.gameObject.SetActive(_s.EnemyAlive);
            enemy.position = _home + Vector3.up * (Mathf.Sin(Time.time * 2) * 0.15f);
            enemy.localScale = Vector3.one * ((_s.IsBoss ? 2.4f : 1.4f) * (1 + _punch));
            beam.enabled = _beam > 0 && _s.EnemyAlive;
            if (!beam.enabled) return;
            beam.widthMultiplier = 0.12f * Mathf.Max(1, (float)_s.LaserStats["beams"]);
            beam.SetPosition(0, muzzle.position);
            beam.SetPosition(1, enemy.position);
        }
    }
}
