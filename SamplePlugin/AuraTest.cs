using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Overlays.UiOverlay;

namespace SamplePlugin;

// Holds one aura, in one of KamiToolKit's own see-through game windows.
public sealed class AuraNode(OverlayLayer layer) : OverlayNode
{
    public override OverlayLayer OverlayLayer => layer;
    protected override void OnUpdate() { }
}

// Auras > Additional Auras, step 1: ONE made-up aura of our own as a native element, to find out if it works: the right
// layer, and clicks that go through or not. Nothing here is saved, and no game piece is touched.
public sealed unsafe class AuraTest : IDisposable
{
    // Not settings: off again after a reload.
    public bool Show;
    public bool ClickThrough = true;
    public OverlayLayer Layer = OverlayLayer.BehindUserInterface;
    public int X = 600, Y = 400;
    public int Clicks { get; private set; }

    private const int Size = 40;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly AuraIcons icons;
    private readonly NameplateDebuffs look = new() { Size = Size };
    private readonly List<ShownDebuff> auras = [];
    private OverlayController? controller;
    private AuraNode? node;
    private CollisionNode? clickZone;
    private DebuffSlot? slot;
    private (bool ClickThrough, OverlayLayer Layer) made;
    private bool failed;

    public AuraTest(Plugin plugin)
    {
        this.plugin = plugin;
        icons = new AuraIcons(texts);
        // Registered before KamiToolKit's own listeners (made later), so our pieces are gone before the windows are.
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, "NamePlate", OnWindowsClosing);
        foreach (var name in WindowNames)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnWindowsClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // KamiToolKit's windows, back to front (OverlayLayer.cs in its source).
    private static readonly string[] WindowNames = ["KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    public static string WindowOf(OverlayLayer layer) => WindowNames[(int)layer];

    // For the window: what is going on.
    public string State => failed ? "Failed, see /xllog." : !Show ? "Off." : slot == null ? "Waiting for the game window..." : "Showing.";

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindowsClosing);
        try
        {
            Remove();
            controller?.Dispose();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "AuraTest: cleaning up failed.");
        }
        icons.Dispose();
        texts.Dispose();
    }

    private void OnWindowsClosing(AddonEvent type, AddonArgs args)
    {
        try
        {
            Remove();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "AuraTest: removing the aura failed.");
        }
    }

    private void OnUpdate(IFramework framework)
    {
        try
        {
            var wanted = Show && !failed && Plugin.KamiReady && plugin.Configuration.AurasEnabled && Plugin.ObjectTable.LocalPlayer != null;
            if (!wanted || (node != null && made != (ClickThrough, Layer)) || slot is { AnyGone: true })
                Remove();
            if (!wanted)
                return;

            if (controller == null)
            {
                controller = new OverlayController();
                controller.EnableAsync().ContinueWith(t =>
                {
                    if (t.Exception != null)
                    {
                        failed = true;
                        Plugin.Log.Error(t.Exception, "AuraTest: KamiToolKit could not open its windows.");
                    }
                });
            }

            if (node == null)
            {
                made = (ClickThrough, Layer);
                node = new AuraNode(Layer) { Size = new Vector2(Size) };
                if (!ClickThrough)
                {
                    clickZone = new CollisionNode { Size = new Vector2(Size) };
                    clickZone.AddEvent(AtkEventType.MouseClick, () => Clicks++);
                    clickZone.TextTooltip = new Lumina.Text.SeStringBuilder().Append("N'yar'pit test aura").ToReadOnlySeString();
                    clickZone.AttachNode(node);
                }
                controller.AddNode(node);
            }

            var place = new Vector2(X, Y);
            if (node.Position != place)
                node.Position = place;

            // Attached as soon as KamiToolKit's window is ready.
            var native = (AtkResNode*)node.Node;
            if (native == null || native->ParentNode == null)
                return;
            slot ??= AuraIcons.NewSlot(native, NodePosition.AsLastChild, true);

            texts.NewFrame(2);
            DebuffReader.ReadTest(1, auras);
            if (auras.Count == 0)
                return;
            icons.LayoutSquare(slot, auras[0], Vector2.Zero, 1f, 0f, 0f, look, false);
            icons.IconText(slot.Time, DebuffReader.TimeText(auras[0].SecondsLeft), Vector2.Zero, 1f, Vector2.Zero, new Vector2(Size),
                look.TimeAnchor, look.TimeX, look.TimeY, look.TimeSize, look.TimeFont, look.TimeBold);
        }
        catch (Exception ex)
        {
            failed = true;
            Plugin.Log.Error(ex, "AuraTest failed.");
        }
    }

    private void Remove()
    {
        // Front to back: our pieces first, then what holds them.
        var oldSlot = slot;
        var oldZone = clickZone;
        var oldNode = node;
        slot = null;
        clickZone = null;
        node = null;
        oldSlot?.DisposeAll();
        oldZone?.Dispose();
        if (oldNode != null)
            controller?.RemoveNode(oldNode);
    }
}
