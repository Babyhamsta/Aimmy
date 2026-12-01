using System.Collections.Concurrent;
using Gma.System.MouseKeyHook;
using System.Windows.Forms;

namespace InputLogic
{
    internal class InputBindingManager
    {
        private IKeyboardMouseEvents? _mEvents;
        private readonly Dictionary<string, string> bindings = [];
        private static readonly ConcurrentDictionary<string, bool> isHolding = [];
        private static int _aimReleaseVersion;
        internal static int AimReleaseVersion => Volatile.Read(ref _aimReleaseVersion);
        private void Release(string bindingId)
        {
            isHolding[bindingId] = false;
            if (bindingId is "Aim Keybind" or "Second Aim Keybind" &&
                !IsHoldingBinding("Aim Keybind") && !IsHoldingBinding("Second Aim Keybind"))
                Interlocked.Increment(ref _aimReleaseVersion);
            OnBindingReleased?.Invoke(bindingId);
        }

        private string? settingBindingId = null;

        public event Action<string, string>? OnBindingSet;

        public event Action<string>? OnBindingPressed;

        public event Action<string>? OnBindingReleased;

        public static bool IsHoldingBinding(string bindingId) => isHolding.TryGetValue(bindingId, out bool holding) && holding;

        public void SetupDefault(string bindingId, string keyCode)
        {
            bindings[bindingId] = keyCode;
            isHolding[bindingId] = false;
            OnBindingSet?.Invoke(bindingId, keyCode);
            EnsureHookEvents();
        }

        public void StartListeningForBinding(string bindingId)
        {
            settingBindingId = bindingId;
            EnsureHookEvents();
        }

        private void EnsureHookEvents()
        {
            if (_mEvents == null)
            {
                _mEvents = Hook.GlobalEvents();
                _mEvents.KeyDown += GlobalHookKeyDown!;
                _mEvents.MouseDown += GlobalHookMouseDown!;
                _mEvents.KeyUp += GlobalHookKeyUp!;
                _mEvents.MouseUp += GlobalHookMouseUp!;
            }
        }

        private void GlobalHookKeyDown(object sender, KeyEventArgs e)
        {
            string keyCode = e.KeyCode.ToString();
            if (settingBindingId != null)
            {
                bindings[settingBindingId] = keyCode;
                OnBindingSet?.Invoke(settingBindingId, keyCode);
                settingBindingId = null;
            }
            else
            {
                foreach (var binding in bindings)
                {
                    if (binding.Value == keyCode)
                    {
                        isHolding[binding.Key] = true;
                        OnBindingPressed?.Invoke(binding.Key);
                    }
                }
            }
        }

        private void GlobalHookMouseDown(object sender, MouseEventArgs e)
        {
            string keyCode = e.Button.ToString();
            if (settingBindingId != null)
            {
                bindings[settingBindingId] = keyCode;
                OnBindingSet?.Invoke(settingBindingId, keyCode);
                settingBindingId = null;
            }
            else
            {
                foreach (var binding in bindings)
                {
                    if (binding.Value == keyCode)
                    {
                        isHolding[binding.Key] = true;
                        OnBindingPressed?.Invoke(binding.Key);
                    }
                }
            }
        }

        private void GlobalHookKeyUp(object sender, KeyEventArgs e)
        {
            string keyCode = e.KeyCode.ToString();
            foreach (var binding in bindings)
            {
                if (binding.Value == keyCode)
                {
                    Release(binding.Key);
                }
            }
        }

        private void GlobalHookMouseUp(object sender, MouseEventArgs e)
        {
            string keyCode = e.Button.ToString();
            foreach (var binding in bindings)
            {
                if (binding.Value == keyCode)
                {
                    Release(binding.Key);
                }
            }
        }

        public void StopListening()
        {
            if (_mEvents != null)
            {
                _mEvents.KeyDown -= GlobalHookKeyDown!;
                _mEvents.MouseDown -= GlobalHookMouseDown!;
                _mEvents.KeyUp -= GlobalHookKeyUp!;
                _mEvents.MouseUp -= GlobalHookMouseUp!;
                _mEvents.Dispose();
                _mEvents = null;
            }
        }
    }
}