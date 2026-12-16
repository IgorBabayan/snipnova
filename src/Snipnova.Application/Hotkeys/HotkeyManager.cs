using Snipnova.Application.Abstractions;
using Snipnova.Application.Capture;
using Snipnova.Core.Input;
using Snipnova.Core.Settings;

namespace Snipnova.Application.Hotkeys;

public enum HotkeyBindingState
{
    Unassigned,
    Active,
    Invalid,
    Duplicate,
    Conflict,
    Unsupported,
}

/// <summary>A short, user facing summary of shortcuts that are not working.</summary>
public sealed record HotkeyProblemReport(string Message, string Detail);

public sealed record HotkeyBinding(CaptureTrigger Trigger, string Label, string Gesture, HotkeyBindingState State, string Message);

/// <summary>Keeps the global shortcuts in sync with the settings and reports conflicts.</summary>
public sealed class HotkeyManager : IDisposable
{
    private readonly IGlobalHotkeyService _service;
    private readonly ISettingsService _settings;
    private readonly IPlatformCapabilitiesService _capabilities;
    private readonly ISystemShortcutOverride _systemOverride;
    private string _appliedSignature = "\0";

    public HotkeyManager(
        IGlobalHotkeyService service,
        ISettingsService settings,
        IPlatformCapabilitiesService capabilities,
        ISystemShortcutOverride systemOverride)
    {
        _service = service;
        _settings = settings;
        _capabilities = capabilities;
        _systemOverride = systemOverride;
        _service.Pressed += OnPressed;
        _settings.Changed += OnSettingsChanged;
    }

    /// <summary>Raised on a background thread.</summary>
    public event Action<CaptureTrigger>? Triggered;
    public event Action? BindingsChanged;

    public IReadOnlyList<HotkeyBinding> Bindings { get; private set; } = [];

    public static IReadOnlyList<(CaptureTrigger Trigger, string Label, string Gesture)> Describe(ShortcutSettings s) =>
    [
        (CaptureTrigger.Toolbar, "Open capture toolbar", s.OpenToolbar),
        (CaptureTrigger.Rectangle, "Capture rectangle", s.Rectangle),
        (CaptureTrigger.ActiveWindow, "Capture active window", s.ActiveWindow),
        (CaptureTrigger.Application, "Capture application", s.Application),
        (CaptureTrigger.Fullscreen, "Capture fullscreen", s.Fullscreen),
    ];

    /// <summary>
    /// Summarizes the shortcuts that are not usable, or null when every configured shortcut works.
    /// Unassigned shortcuts are a choice, not a problem.
    /// </summary>
    public static HotkeyProblemReport? DescribeProblems(IReadOnlyList<HotkeyBinding> bindings)
    {
        var problems = bindings
            .Where(b => b.State is not (HotkeyBindingState.Active or HotkeyBindingState.Unassigned))
            .ToArray();
        if (problems.Length == 0) return null;

        var first = problems[0];
        var message = problems.Length == 1
            ? $"The \"{first.Label}\" shortcut is not working"
            : $"{problems.Length} shortcuts are not working";
        var detail = first.Message.Length > 0
            ? first.Message
            : $"{first.Gesture} could not be registered.";
        return new HotkeyProblemReport(message, detail);
    }

    /// <summary>Checks the configured shortcuts against each other without touching the system.</summary>
    public static IReadOnlyList<HotkeyBinding> Validate(ShortcutSettings shortcuts)
    {
        var entries = Describe(shortcuts);
        var result = new List<HotkeyBinding>(entries.Count);
        var seen = new Dictionary<HotkeyGesture, string>();
        foreach (var (trigger, label, text) in entries)
        {
            if (string.IsNullOrWhiteSpace(text))
                result.Add(new HotkeyBinding(trigger, label, "", HotkeyBindingState.Unassigned, ""));
            else if (!HotkeyGesture.TryParse(text, out var gesture))
                result.Add(new HotkeyBinding(trigger, label, text, HotkeyBindingState.Invalid, "This is not a valid shortcut."));
            else if (seen.TryGetValue(gesture, out var other))
                result.Add(new HotkeyBinding(trigger, label, gesture.ToString(), HotkeyBindingState.Duplicate, $"Already used by \"{other}\"."));
            else
            {
                seen.Add(gesture, label);
                result.Add(new HotkeyBinding(trigger, label, gesture.ToString(), HotkeyBindingState.Active, ""));
            }
        }

        return result;
    }

    public void Apply()
    {
        var shortcuts = _settings.Current.Shortcuts;
        _appliedSignature = Signature(shortcuts);
        var caps = _capabilities.Current;
        var validated = Validate(shortcuts);
        var result = new List<HotkeyBinding>(validated.Count);

        _service.UnregisterAll();
        foreach (var binding in validated)
        {
            if (binding.State != HotkeyBindingState.Active)
            {
                result.Add(binding);
                continue;
            }

            if (!caps.GlobalHotkeys)
            {
                result.Add(binding with { State = HotkeyBindingState.Unsupported, Message = caps.HotkeyGuidance });
                continue;
            }

            var gesture = HotkeyGesture.Parse(binding.Gesture);
            var registration = _service.Register(binding.Trigger.ToString(), gesture);
            var status = registration.Status;
            var diagnostic = registration.Diagnostic;
            result.Add(status switch
            {
                // Registering can succeed while the system still swallows the key, so this is a conflict too.
                HotkeyRegistrationStatus.Registered when _systemOverride.OverriddenShortcut == gesture => binding with
                {
                    State = HotkeyBindingState.Conflict,
                    Message = _systemOverride.Description,
                },
                HotkeyRegistrationStatus.Registered => binding,
                HotkeyRegistrationStatus.Conflict => binding with
                {
                    State = HotkeyBindingState.Conflict,
                    Message = Join($"{binding.Gesture} is already used by the system or another application.", diagnostic, caps.HotkeyGuidance),
                },
                HotkeyRegistrationStatus.Unsupported => binding with
                {
                    State = HotkeyBindingState.Unsupported,
                    Message = Join(diagnostic, caps.HotkeyGuidance),
                },
                _ => binding with
                {
                    State = HotkeyBindingState.Invalid,
                    Message = Join("This key cannot be used as a global shortcut here.", diagnostic),
                },
            });
        }

        Bindings = result;
        BindingsChanged?.Invoke();
    }

    public void Dispose()
    {
        _service.Pressed -= OnPressed;
        _settings.Changed -= OnSettingsChanged;
        _service.UnregisterAll();
    }

    private static string Join(params string[] parts) => string.Join(' ', parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>The last shortcut that actually reached Snipnova, for telling "never arrives" from "arrives but fails".</summary>
    public (string Label, DateTimeOffset At)? LastReceived { get; private set; }

    /// <summary>Raised on a background thread whenever a shortcut arrives.</summary>
    public event Action? Received;

    private void OnPressed(string id)
    {
        if (!Enum.TryParse<CaptureTrigger>(id, out var trigger)) return;
        var label = Bindings.FirstOrDefault(b => b.Trigger == trigger)?.Label ?? trigger.ToString();
        LastReceived = (label, DateTimeOffset.Now);
        Received?.Invoke();
        Triggered?.Invoke(trigger);
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        if (Signature(settings.Shortcuts) != _appliedSignature) Apply();
    }

    private static string Signature(ShortcutSettings s) =>
        string.Join('|', s.OpenToolbar, s.Rectangle, s.ActiveWindow, s.Application, s.Fullscreen);
}
