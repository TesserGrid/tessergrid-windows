using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class ModelsAndSettingsTests
{
    [Theory]
    [InlineData("a", 0x41u)]
    [InlineData("Z", 0x5Au)]
    [InlineData("0", 0x30u)]
    [InlineData("9", 0x39u)]
    [InlineData("]", 0xDDu)]
    [InlineData("[", 0xDBu)]
    [InlineData(";", 0xBAu)]
    [InlineData("=", 0xBBu)]
    [InlineData(",", 0xBCu)]
    [InlineData("-", 0xBDu)]
    [InlineData(".", 0xBEu)]
    [InlineData("/", 0xBFu)]
    [InlineData("`", 0xC0u)]
    [InlineData("\\", 0xDCu)]
    [InlineData("'", 0xDEu)]
    [InlineData("Left", 0x25u)]
    [InlineData("up", 0x26u)]
    [InlineData("RIGHT", 0x27u)]
    [InlineData("Down", 0x28u)]
    [InlineData("Return", 0x0Du)]
    [InlineData("enter", 0x0Du)]
    [InlineData("space", 0x20u)]
    [InlineData("tab", 0x09u)]
    [InlineData("Escape", 0x1Bu)]
    [InlineData("esc", 0x1Bu)]
    [InlineData("backspace", 0x08u)]
    [InlineData("delete", 0x2Eu)]
    [InlineData("Page_Up", 0x21u)]
    [InlineData("pgup", 0x21u)]
    [InlineData("Page_Down", 0x22u)]
    [InlineData("pgdn", 0x22u)]
    [InlineData("Home", 0x24u)]
    [InlineData("End", 0x23u)]
    [InlineData("bracketright", 0xDDu)]
    [InlineData("bracketleft", 0xDBu)]
    [InlineData("F1", 0x70u)]
    [InlineData("f12", 0x7Bu)]
    [InlineData("unknown_key", 0u)]
    public void ShortcutBinding_ToWin32VirtualKey_MapsAllSupportedKeys(string key, uint expectedVk)
    {
        var binding = new ShortcutBinding(key, new ShortcutModifiers(Control: true));
        Assert.Equal(expectedVk, binding.ToWin32VirtualKey());
    }

    [Theory]
    [InlineData(0x41u, "a")]
    [InlineData(0x5Au, "z")]
    [InlineData(0x35u, "5")]
    [InlineData(0x25u, "Left")]
    [InlineData(0x26u, "Up")]
    [InlineData(0x27u, "Right")]
    [InlineData(0x28u, "Down")]
    [InlineData(0x0Du, "Return")]
    [InlineData(0x20u, "space")]
    [InlineData(0x21u, "Page_Up")]
    [InlineData(0x22u, "Page_Down")]
    [InlineData(0x23u, "End")]
    [InlineData(0x24u, "Home")]
    [InlineData(0xDDu, "bracketright")]
    [InlineData(0xDBu, "bracketleft")]
    [InlineData(0x70u, "F1")]
    [InlineData(0x7Bu, "F12")]
    [InlineData(0x00u, null)]
    [InlineData(0xFFu, null)]
    public void ShortcutBinding_KeyNameFromWin32VirtualKey_MapsAndRoundTrips(uint vk, string? expected)
    {
        var keyName = ShortcutBinding.KeyNameFromWin32VirtualKey(vk);
        Assert.Equal(expected, keyName);
        if (keyName is not null)
        {
            Assert.Equal(vk, new ShortcutBinding(keyName, default).ToWin32VirtualKey());
        }
    }

    [Fact]
    public void ShortcutModifiersAndBinding_FormatDisplayCanonicalKeyAndWin32Flags()
    {
        var none = new ShortcutModifiers();
        Assert.False(none.HasAny);
        Assert.Equal(0x0000u, none.ToWin32Modifiers());

        var all = new ShortcutModifiers(Control: true, Alt: true, Shift: true, Win: true);
        Assert.True(all.HasAny);
        Assert.Equal(0x000Fu, all.ToWin32Modifiers());
        Assert.Equal(0x0001u, new ShortcutModifiers(Alt: true).ToWin32Modifiers());
        Assert.Equal(0x0002u, new ShortcutModifiers(Control: true).ToWin32Modifiers());
        Assert.Equal(0x0004u, new ShortcutModifiers(Shift: true).ToWin32Modifiers());
        Assert.Equal(0x0008u, new ShortcutModifiers(Win: true).ToWin32Modifiers());

        Assert.Equal("Ctrl+Alt+←", new ShortcutBinding("Left", new(Control: true, Alt: true)).FormatDisplay());
        Assert.Equal("Ctrl+Alt+Shift+Win+]", new ShortcutBinding("bracketright", all).FormatDisplay());
        Assert.Equal("Ctrl+Enter", new ShortcutBinding("Return", new(Control: true)).FormatDisplay());
        Assert.Equal("Alt+Z", new ShortcutBinding("z", new(Alt: true)).FormatDisplay());
        Assert.Equal("Ctrl+PgUp", new ShortcutBinding("Page_Up", new(Control: true)).FormatDisplay());

        Assert.Equal("ctrl+alt+left", new ShortcutBinding("  Left ", new(Control: true, Alt: true)).CanonicalKey());
        Assert.Equal("ctrl+alt+shift+win+bracketright", new ShortcutBinding("BracketRight", all).CanonicalKey());
    }

    [Fact]
    public void ShortcutCatalog_CoversAll43ActionsWithoutDefaultConflicts()
    {
        Assert.Equal(43, ShortcutCatalog.AllActions.Count);
        var defaults = ShortcutCatalog.DefaultWindowsShortcuts();
        Assert.Equal(22, defaults.Count);
        Assert.Empty(ShortcutCatalog.FindConflicts(defaults));

        Assert.Equal(ShortcutCategory.Move, ShortcutCatalog.AllCategories[0]);
        Assert.Equal(ShortcutCategory.Focus, ShortcutCatalog.AllCategories[1]);
        foreach (var focusAction in new[]
        {
            ShortcutAction.FocusLeft,
            ShortcutAction.FocusRight,
            ShortcutAction.FocusUp,
            ShortcutAction.FocusDown,
        })
        {
            Assert.Equal(ShortcutCategory.Focus, ShortcutCatalog.Metadata[focusAction].Category);
            Assert.False(defaults.ContainsKey(focusAction));
        }
        Assert.Equal(ShortcutCategory.QuickSnap, ShortcutCatalog.Metadata[ShortcutAction.TileDwindle].Category);
        Assert.False(defaults.ContainsKey(ShortcutAction.TileDwindle));

        foreach (var action in ShortcutCatalog.AllActions)
        {
            Assert.True(ShortcutCatalog.Metadata.ContainsKey(action));
            var jsonKey = ShortcutCatalog.Metadata[action].JsonKey;
            Assert.True(ShortcutCatalog.TryParseJsonKey(jsonKey.ToUpperInvariant(), out var parsed));
            Assert.Equal(action, parsed);
            if (defaults.TryGetValue(action, out var binding))
            {
                Assert.True(binding.ToWin32VirtualKey() > 0);
                Assert.True(binding.Modifiers.HasAny);
            }
        }

        Assert.False(ShortcutCatalog.TryParseJsonKey("nonExistentAction", out _));
    }

    [Theory]
    [InlineData("shift", DragTriggerModifier.Shift)]
    [InlineData("WIN", DragTriggerModifier.Win)]
    [InlineData("windows", DragTriggerModifier.Win)]
    [InlineData("super", DragTriggerModifier.Win)]
    [InlineData("meta", DragTriggerModifier.Win)]
    [InlineData("command", DragTriggerModifier.Win)]
    [InlineData("alt", DragTriggerModifier.Alt)]
    [InlineData("option", DragTriggerModifier.Alt)]
    [InlineData("ctrl", DragTriggerModifier.Control)]
    [InlineData("control", DragTriggerModifier.Control)]
    [InlineData("none", DragTriggerModifier.None)]
    [InlineData("unknown", DragTriggerModifier.Shift)]
    [InlineData(null, DragTriggerModifier.Shift)]
    public void ModifierLabels_ParseDragTrigger_MapsCrossPlatformNames(string? raw, DragTriggerModifier expected)
    {
        Assert.Equal(expected, ModifierLabels.ParseDragTrigger(raw));
    }

    [Theory]
    [InlineData("automatic", SweepModifier.Automatic)]
    [InlineData("option", SweepModifier.Alt)]
    [InlineData("alt", SweepModifier.Alt)]
    [InlineData("shift", SweepModifier.Shift)]
    [InlineData("ctrl", SweepModifier.Control)]
    [InlineData("control", SweepModifier.Control)]
    [InlineData("command", SweepModifier.Win)]
    [InlineData("super", SweepModifier.Win)]
    [InlineData("invalid", SweepModifier.Automatic)]
    [InlineData(null, SweepModifier.Automatic)]
    public void ModifierLabels_ParseSweepModifier_MapsCrossPlatformNames(string? raw, SweepModifier expected)
    {
        Assert.Equal(expected, ModifierLabels.ParseSweepModifier(raw));
    }

    [Fact]
    public void ModifierLabels_ResolveSecondarySweepModifier_AvoidsTriggerCollisions()
    {
        // Automatic defaults to Alt unless drag trigger is Alt (then Shift)
        Assert.Equal((DragTriggerModifier.Alt, "Alt"), ModifierLabels.ResolveSecondarySweepModifier(DragTriggerModifier.Shift, SweepModifier.Automatic));
        Assert.Equal((DragTriggerModifier.Shift, "Shift"), ModifierLabels.ResolveSecondarySweepModifier(DragTriggerModifier.Alt, SweepModifier.Automatic));
        Assert.Equal((DragTriggerModifier.Alt, "Alt"), ModifierLabels.ResolveSecondarySweepModifier(DragTriggerModifier.None, SweepModifier.Automatic));

        // Explicit non-colliding preference is honored
        Assert.Equal((DragTriggerModifier.Control, "Ctrl"), ModifierLabels.ResolveSecondarySweepModifier(DragTriggerModifier.Shift, SweepModifier.Control));
        Assert.Equal((DragTriggerModifier.Win, "Win"), ModifierLabels.ResolveSecondarySweepModifier(DragTriggerModifier.Shift, SweepModifier.Win));

        // Explicit preference colliding with drag trigger falls back safely
        Assert.Equal((DragTriggerModifier.Alt, "Alt"), ModifierLabels.ResolveSecondarySweepModifier(DragTriggerModifier.Shift, SweepModifier.Shift));
        Assert.Equal((DragTriggerModifier.Shift, "Shift"), ModifierLabels.ResolveSecondarySweepModifier(DragTriggerModifier.Alt, SweepModifier.Alt));
        Assert.Equal((DragTriggerModifier.Alt, "Alt"), ModifierLabels.ResolveSecondarySweepModifier(DragTriggerModifier.Control, SweepModifier.Control));

        // Display names and JSON round-trips for all enum values
        foreach (var trigger in ModifierLabels.AllDragTriggers)
        {
            Assert.False(string.IsNullOrWhiteSpace(trigger.DisplayName()));
            Assert.Equal(trigger, ModifierLabels.ParseDragTrigger(trigger.ToJsonString()));
        }
        foreach (var sweep in ModifierLabels.AllSweepModifiers)
        {
            Assert.False(string.IsNullOrWhiteSpace(sweep.DisplayName()));
            Assert.Equal(sweep, ModifierLabels.ParseSweepModifier(sweep.ToJsonString()));
        }
    }

    [Fact]
    public void WindowFrameHistory_EnforcesDepthLimitDeduplicationAnd200WindowLruCap()
    {
        var history = new WindowFrameHistory<string>(maxDepthPerWindow: 20, maxTrackedWindows: 200);

        // Consecutive nearly identical frames (within 1px) deduplicate
        history.Record(new GridRect(10, 10, 500, 400), "w1");
        history.Record(new GridRect(10.5, 10.5, 500, 400), "w1");
        Assert.Equal(new GridRect(10, 10, 500, 400), history.PopLast("w1"));
        Assert.Null(history.PopLast("w1"));

        // 25 distinct frames -> oldest 5 evicted, remaining 20 popped LIFO
        for (var i = 0; i < 25; i++)
        {
            history.Record(new GridRect(i * 10, 0, 300, 300), "w1");
        }
        var popped = new List<GridRect>();
        while (history.PopLast("w1") is { } frame)
        {
            popped.Add(frame);
        }
        Assert.Equal(20, popped.Count);
        Assert.Equal(240, popped[0].X);  // Most recent (i=24)
        Assert.Equal(50, popped[^1].X);  // Oldest retained (i=5)

        // 200-window LRU cap: record win-0 .. win-199, touch win-0, add win-200 -> win-1 evicted, win-0 kept
        for (var i = 0; i < 200; i++)
        {
            history.Record(new GridRect(i * 5, 0, 200, 200), $"win-{i}");
        }
        history.Record(new GridRect(0, 0, 200, 200), "win-0"); // Touch win-0 (dedup still refreshes recency)
        history.Record(new GridRect(1000, 0, 200, 200), "win-200");

        Assert.NotNull(history.PopLast("win-0"));
        Assert.Null(history.PopLast("win-1")); // Evicted as LRU
        Assert.NotNull(history.PopLast("win-200"));

        // Clear single window vs ClearAll
        history.Clear("win-2");
        Assert.Null(history.PopLast("win-2"));
        Assert.NotNull(history.PopLast("win-3"));

        history.ClearAll();
        Assert.Null(history.PopLast("win-4"));
    }
}
