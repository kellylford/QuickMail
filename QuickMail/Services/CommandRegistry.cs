using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.Models;

namespace QuickMail.Services;

/// <summary>
/// Holds all registered <see cref="CommandDefinition"/> instances and resolves
/// keyboard gestures to commands, respecting user-defined overrides.
/// </summary>
public sealed class CommandRegistry : ICommandRegistry
{
    private readonly Dictionary<string, CommandDefinition> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ParsedOverride> _userOverrides = [];

    private readonly record struct ParsedOverride(string CommandId, Key Key, ModifierKeys Modifiers);

    public event EventHandler? BindingsChanged;

    public void Register(CommandDefinition command)
    {
        _byId[command.Id] = command;
        command.GestureText = EffectiveGestureText(command);
        BindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Unregister(string id)
    {
        if (_byId.Remove(id))
            BindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public string GetGestureText(string id) => FindById(id)?.GestureText ?? string.Empty;

    // The user's binding when there is one, else the default. The first binding wins when a
    // command has several, matching the one the Settings Keyboard tab shows.
    private string EffectiveGestureText(CommandDefinition command)
    {
        foreach (var o in _userOverrides)
        {
            if (string.Equals(o.CommandId, command.Id, StringComparison.OrdinalIgnoreCase))
                return GestureHelper.FormatForDisplay(o.Key, o.Modifiers);
        }
        return command.DefaultGestureText;
    }

    public IReadOnlyList<CommandDefinition> GetAll() =>
        _byId.Values.OrderBy(c => c.Category).ThenBy(c => c.Title).ToList();

    public CommandDefinition? FindById(string id) =>
        _byId.TryGetValue(id, out var cmd) ? cmd : null;

    public CommandDefinition? FindByGesture(Key key, ModifierKeys modifiers)
    {
        if (key == Key.None) return null;

        // User overrides take precedence — but only when their CommandId still resolves
        // to a registered command. Orphan overrides (e.g. saved-view hotkeys whose view
        // was later deleted) used to swallow the keypress by returning null from this
        // method instead of falling through to defaults.  When two overrides claim the
        // same gesture (one orphan, one live), the live one must still fire.
        // We also need to know which *live* command IDs have overrides, so a default
        // gesture isn't suppressed by an orphan binding for a deleted command.
        CommandDefinition? overrideHit = null;
        var suppressed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var binding in _userOverrides)
        {
            var cmd = FindById(binding.CommandId);
            if (cmd == null) continue;            // orphan binding — ignore entirely
            suppressed.Add(binding.CommandId);    // live override — suppress this command's default

            if (binding.Key != key || binding.Modifiers != modifiers) continue;
            overrideHit ??= cmd;

            // An override that is available for the current focus wins outright, as it always has.
            // One that is NOT available must fall through to the defaults below instead of being
            // returned: the dispatcher does a single lookup and does nothing when what it gets back
            // is unavailable, so returning it here swallows the keystroke. That matters wherever two
            // commands share a gesture and are told apart by focus — Delete for mail.delete and
            // folder.delete, Alt+Up/Alt+Down for the unread jumps and the account moves. Recording
            // one of the pair's own default as a custom binding is a natural thing to do, and it
            // used to make the other one unreachable by keyboard while its menu still advertised
            // the key. overrideHit is kept as the last resort so a lone unavailable override still
            // beats an unrelated default, exactly as before.
            if (cmd.IsAvailable?.Invoke() ?? true) return cmd;
        }

        // Fall back to default gestures (skipping any command that has a live override).
        // When several commands share a default gesture (e.g. Delete → mail.delete and
        // folder.delete), prefer whichever is currently available for the focus; fall back to the
        // first match so the dispatcher's own availability check still applies.
        CommandDefinition? firstMatch = null;
        foreach (var cmd in _byId.Values)
        {
            if (suppressed.Contains(cmd.Id)) continue;
            if (cmd.DefaultKey == key && cmd.DefaultModifiers == modifiers)
            {
                firstMatch ??= cmd;
                if (cmd.IsAvailable?.Invoke() ?? true)
                    return cmd;
            }
        }

        // An unavailable override still outranks an unavailable default: it is the binding the user
        // made, and either way the dispatcher will decline to run it.
        return overrideHit ?? firstMatch;
    }

    /// <summary>
    /// Returns the set of CommandIds in the user-override list that don't correspond to
    /// any registered command. Used by the app to prune stale entries from hotkeys.json
    /// after all commands (including saved-view commands) have been registered.
    /// </summary>
    public IReadOnlyList<string> GetOrphanOverrideCommandIds() =>
        _userOverrides
            .Select(o => o.CommandId)
            .Where(id => !_byId.ContainsKey(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public void ApplyUserOverrides(IEnumerable<HotkeyBinding> bindings)
    {
        _userOverrides.Clear();
        foreach (var b in bindings)
        {
            if (string.IsNullOrEmpty(b.CommandId)) continue;

            // An explicit "no key" override (#1044): it still suppresses the command's default in
            // FindByGesture, and a Key.None override never matches a keystroke.
            if (b.IsNoKey)
            {
                _userOverrides.Add(new ParsedOverride(b.CommandId, Key.None, ModifierKeys.None));
                continue;
            }

            // Prefer the authoritative Gesture string written by current code.
            if (!string.IsNullOrEmpty(b.Gesture)
                && GestureHelper.TryParse(b.Gesture, out var key, out var mods))
            {
                _userOverrides.Add(new ParsedOverride(b.CommandId, key, mods));
                continue;
            }

            // Migrate any pre-existing legacy integer-format entries.
            if (b.Key != 0)
                _userOverrides.Add(new ParsedOverride(b.CommandId, (Key)b.Key, (ModifierKeys)b.Modifiers));
        }

        foreach (var cmd in _byId.Values)
            cmd.GestureText = EffectiveGestureText(cmd);
        BindingsChanged?.Invoke(this, EventArgs.Empty);
    }
}
