using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AIGameStudio.Gameplay
{
    /// <summary>
    /// Named actions for keyboard, mouse, gamepad and touch. Gameplay reads this and never a device, so a test, a replay, an on-screen button or
    /// QA automation can drive the same code through <see cref="SetVirtualMove"/> and <see cref="PressVirtual"/>.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public sealed class PlayerInputSource : MonoBehaviour
    {
        public const string Jump = "Jump", Dash = "Dash", Attack = "Attack", Skill = "Skill", Interact = "Interact", Pause = "Pause";

        private InputActionMap _map;
        private InputAction _move, _look;
        private readonly Dictionary<string, InputAction> _buttons = new Dictionary<string, InputAction>();
        private Vector2? _virtualMove;

        public event Action<string> Pressed, Released;

        public Vector2 Move => _virtualMove ?? Vector2.ClampMagnitude(_move.ReadValue<Vector2>(), 1);
        public Vector2 Look => _look.ReadValue<Vector2>();
        public bool Held(string action) => _buttons[action].IsPressed();

        private void Awake()
        {
            _map = new InputActionMap("Player");
            _move = _map.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            foreach (var k in new[] { "wasd", "Arrow" })
                _move.AddCompositeBinding("2DVector").With("Up", k == "wasd" ? "<Keyboard>/w" : "<Keyboard>/upArrow").With("Down", k == "wasd" ? "<Keyboard>/s" : "<Keyboard>/downArrow")
                    .With("Left", k == "wasd" ? "<Keyboard>/a" : "<Keyboard>/leftArrow").With("Right", k == "wasd" ? "<Keyboard>/d" : "<Keyboard>/rightArrow");
            _move.AddBinding("<Gamepad>/leftStick");
            _look = _map.AddAction("Look", InputActionType.Value, "<Mouse>/delta", expectedControlLayout: "Vector2");
            _look.AddBinding("<Gamepad>/rightStick").WithProcessor("scaleVector2(x=12,y=12)");
            Button(Jump, "<Keyboard>/space", "<Gamepad>/buttonSouth");
            Button(Dash, "<Keyboard>/leftShift", "<Gamepad>/buttonEast");
            Button(Attack, "<Mouse>/leftButton", "<Keyboard>/j", "<Gamepad>/buttonWest");
            Button(Skill, "<Mouse>/rightButton", "<Keyboard>/k", "<Gamepad>/buttonNorth");
            Button(Interact, "<Keyboard>/e", "<Gamepad>/leftShoulder");
            Button(Pause, "<Keyboard>/escape", "<Gamepad>/start");
        }

        private void Button(string name, params string[] bindings)
        {
            var a = _map.AddAction(name, InputActionType.Button);
            foreach (var b in bindings) a.AddBinding(b);
            a.performed += _ => Pressed?.Invoke(name);
            a.canceled += _ => Released?.Invoke(name);
            _buttons[name] = a;
        }

        private void OnEnable() => _map.Enable();
        private void OnDisable() => _map.Disable();
        private void OnDestroy() => _map.Dispose();

        public void SetVirtualMove(Vector2? move) => _virtualMove = move;
        public void PressVirtual(string action) => Pressed?.Invoke(action);
        public void ReleaseVirtual(string action) => Released?.Invoke(action);

        /// <summary>Changed bindings as JSON for the settings file; empty when nothing was rebound.</summary>
        public string SaveBindings() => _map.SaveBindingOverridesAsJson();
        public void LoadBindings(string json) { if (!string.IsNullOrEmpty(json)) _map.LoadBindingOverridesFromJson(json); }

        /// <summary>Waits for the next key or button. Escape cancels. Dispose the result if the menu closes before that.</summary>
        public InputActionRebindingExtensions.RebindingOperation Rebind(string action, int binding, Action<bool> done)
        {
            var a = _buttons[action];
            a.Disable();
            return a.PerformInteractiveRebinding(binding).WithCancelingThrough("<Keyboard>/escape")
                .OnComplete(o => { o.Dispose(); a.Enable(); done?.Invoke(true); }).OnCancel(o => { o.Dispose(); a.Enable(); done?.Invoke(false); }).Start();
        }
    }
}
