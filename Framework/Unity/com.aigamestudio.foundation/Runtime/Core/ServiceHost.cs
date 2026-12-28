using System;
using System.Collections.Generic;

namespace AIGameStudio.Foundation
{
    public interface IInitializable { void Initialize(); }
    public interface ITickable { void Tick(float dt); }

    /// <summary>
    /// Owns the services of one scene or session: created in registration order, disposed in reverse. It replaces singletons, so a test can build
    /// its own host and two sessions never share state. It is not a container: pass dependencies through constructors where the service is registered.
    /// </summary>
    public sealed class ServiceHost : IDisposable
    {
        private readonly List<object> _order = new List<object>();
        private readonly Dictionary<Type, object> _byType = new Dictionary<Type, object>();
        private readonly List<ITickable> _tick = new List<ITickable>();
        private bool _started, _disposed;

        public T Add<T>(T service) where T : class
        {
            if (_started) throw new InvalidOperationException("add services before Start");
            if (_byType.ContainsKey(typeof(T))) throw new InvalidOperationException($"{typeof(T).Name} is registered twice");
            _byType[typeof(T)] = service ?? throw new ArgumentNullException(nameof(service));
            _order.Add(service);
            return service;
        }

        public T Get<T>() where T : class =>
            _byType.TryGetValue(typeof(T), out var s) ? (T)s : throw new InvalidOperationException($"{typeof(T).Name} is not registered");

        public bool TryGet<T>(out T service) where T : class
        {
            bool found = _byType.TryGetValue(typeof(T), out var s);
            service = found ? (T)s : null;
            return found;
        }

        public void Start()
        {
            if (_started) return;
            _started = true;
            foreach (var s in _order)
            {
                (s as IInitializable)?.Initialize();
                if (s is ITickable t) _tick.Add(t);
            }
        }

        public void Tick(float dt)
        {
            for (int i = 0; i < _tick.Count && !_disposed; i++) _tick[i].Tick(dt);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            List<Exception> errors = null;
            for (int i = _order.Count - 1; i >= 0; i--)
            {
                try { (_order[i] as IDisposable)?.Dispose(); }
                catch (Exception e) { (errors ??= new List<Exception>()).Add(e); }      // one failing service must not leak the others
            }
            if (errors != null) throw new AggregateException(errors);
        }
    }
}
