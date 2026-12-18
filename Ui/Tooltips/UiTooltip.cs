using System.Runtime.CompilerServices;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.ContentNames;

namespace RolltheSpire2.Ui.Tooltips;

/// <summary>Shared text and item bindings for surfaces with an anchored tooltip host.</summary>
internal static class UiTooltip
{
    private sealed record ScopeReference(WeakReference<UiTooltipScope>? Scope, WeakReference<Control>? Owner);
    private static readonly ConditionalWeakTable<Control, ScopeReference> Scopes = new();
    private static readonly ConditionalWeakTable<AnchoredTooltipHost, UiTooltipScope> Hosts = new();
    private static readonly ConditionalWeakTable<Control, Binding> Bindings = new();

    internal static void AttachScope(Control root, AnchoredTooltipHost host, Control? bounds = null)
    {
        var scope = Hosts.GetValue(host, value =>
        {
            var created = new UiTooltipScope(root, value);
            value.AddChild(created);
            return created;
        });
        scope.SetBounds(bounds ?? root);
        Scopes.Remove(root);
        Scopes.Add(root, new(new(scope), null));
    }

    // Overlay registration survives Reparent without registering the whole workspace shell.
    internal static void AttachScope(Control root, Control owner)
    {
        Scopes.Remove(root);
        Scopes.Add(root, new(null, new(owner)));
    }

    internal static void DetachScope(Control root)
    {
        Resolve(root)?.Dismiss();
        Scopes.Remove(root);
    }

    internal static bool IsScoped(Control anchor) => Resolve(anchor) is not null;

    internal static void Dismiss(Control anchor)
    {
        if (Bindings.TryGetValue(anchor, out var binding)) binding.Cancel();
    }

    internal static void DismissScope(Control root) => Resolve(root)?.Dismiss();

    // A preview can depend on the current seed, a conditional event, or a held
    // card instance. Defer that work until the entry is actually hovered.
    internal readonly record struct Preview(string Title, string Metadata = "",
        string Description = "", ItemIcon[]? Icons = null);

    internal static void BindPreview(Control anchor, string title, Func<Preview>? resolve = null) =>
        Set(anchor, title, null, resolve ?? (() => new Preview(title)));


    // Each tile owns one binding, even when a picker reuses it for another item.
    // Resolve official rules only on hover. Native, complete card faces own their own display.
    internal static void BindItem(Control anchor, ModelKey key, GameContentKind kind, string name,
        string note = "")
    {
        if (kind is not (GameContentKind.Relic or GameContentKind.Potion or GameContentKind.Card))
        {
            Set(anchor, name);
            return;
        }
        if (anchor.MouseFilter == Control.MouseFilterEnum.Ignore) anchor.MouseFilter = Control.MouseFilterEnum.Pass;
        Set(anchor, string.IsNullOrWhiteSpace(name) ? key.Entry : name, new Item(key, kind, note));
    }

    internal sealed record Item(ModelKey Key, GameContentKind Kind, string Note);

    internal static void Set(Control anchor, string text) => Set(anchor, text, null);

    private static void Set(Control anchor, string text, Item? item, Func<Preview>? preview = null)
    {
        if (string.IsNullOrWhiteSpace(text) && !Bindings.TryGetValue(anchor, out _))
        {
            anchor.TooltipText = string.Empty;
            return;
        }

        var binding = Bindings.GetValue(anchor, value => new Binding(value));
        if (binding.Text == text && binding.Content == item && binding.ResolvePreview == preview)
        {
            binding.UpdateNativeText(anchor);
            return;
        }
        binding.Content = item;
        binding.ResolvePreview = preview;
        binding.Text = text ?? string.Empty;
        binding.UpdateNativeText(anchor);
        binding.Changed();
    }

    internal static bool SetIfScoped(Control anchor, string text)
    {
        // Shared tiles bind while still parentless. Register the deferred binding
        // in both cases; entering a non-Search parent retains the native text.
        bool scoped = IsScoped(anchor);
        Set(anchor, text);
        return scoped;
    }

    internal static void SetItem(OptionButton option, int index, string text)
    {
        var binding = Bindings.GetValue(option, value => new Binding(value));
        binding.Items[index] = text ?? string.Empty;
        // The popup's Window type is known when it opens. Until then keep the
        // original string, including for a native/external-window presentation.
        option.SetItemTooltip(index, text);
        binding.Changed();
    }

    private static UiTooltipScope? Resolve(Control anchor, int redirects = 0)
    {
        if (redirects > 16 || !GodotObject.IsInstanceValid(anchor)) return null;
        for (Node? node = anchor; node is not null; node = node.GetParent())
        {
            if (node is not Control control || !Scopes.TryGetValue(control, out var reference)) continue;
            if (reference.Scope is { } scope && scope.TryGetTarget(out var found) && GodotObject.IsInstanceValid(found))
                return found;
            if (reference.Owner is { } owner && owner.TryGetTarget(out var parent) && GodotObject.IsInstanceValid(parent))
                return Resolve(parent, redirects + 1);
        }
        return null;
    }

    internal sealed class Binding
    {
        internal readonly WeakReference<Control> Anchor;
        internal string Text = string.Empty;
        internal Item? Content;
        internal Func<Preview>? ResolvePreview;
        internal bool IsPreview => Content is not null || ResolvePreview is not null;
        internal readonly Dictionary<int, string> Items = [];
        private WeakReference<UiTooltipScope>? _activeScope;
        private bool _popupOpen;
        private bool _hovered;
        internal bool ExternalPopupReported;

        internal Binding(Control anchor)
        {
            Anchor = new(anchor);
            anchor.TreeEntered += () => UpdateNativeText(anchor);
            anchor.MouseEntered += Enter;
            anchor.MouseExited += () => { _hovered = false; if (!_popupOpen) Leave(); };
            anchor.TreeExiting += () => { _hovered = false; Leave(); };
            anchor.VisibilityChanged += () => { if (!anchor.IsVisibleInTree()) { _hovered = false; Leave(); } };
            if (anchor is OptionButton option)
            {
                option.GetPopup().AboutToPopup += () =>
                {
                    if (Resolve(option) is not { } scope) return;
                    _popupOpen = true;
                    _activeScope = new(scope);
                    scope.Begin(this, popup: true);
                };
                option.GetPopup().PopupHide += () => { _popupOpen = false; Leave(); };
            }
        }

        internal void UpdateNativeText(Control anchor) =>
            anchor.TooltipText = Resolve(anchor) is null ? Text : string.Empty;

        private void Enter()
        {
            _hovered = true;
            if (!Anchor.TryGetTarget(out var anchor) || !GodotObject.IsInstanceValid(anchor)) return;
            if (Resolve(anchor) is not { } scope) { anchor.TooltipText = Text; return; }
            anchor.TooltipText = string.Empty;
            _activeScope = new(scope);
            scope.Begin(this, popup: false);
        }

        internal void Changed()
        {
            if (_activeScope is { } reference && reference.TryGetTarget(out var scope) && GodotObject.IsInstanceValid(scope))
            {
                if (scope.Refresh(this)) return;
            }
            if (_hovered && !string.IsNullOrWhiteSpace(Text)) Enter();
        }

        internal void Cancel()
        {
            _hovered = false;
            Leave();
        }

        private void Leave()
        {
            if (_activeScope is { } reference && reference.TryGetTarget(out var scope) && GodotObject.IsInstanceValid(scope))
                scope.End(this);
            _activeScope = null;
        }
    }
}
