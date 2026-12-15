using System;
using KamiToolKit.UI.Overlays.UiOverlay;

namespace SamplePlugin;

// KamiToolKit's own see-through game windows, shared by Trackers and Unit Frames. One controller for both: two would
// each open their own windows. Opened when the first piece is shown. Main thread only.
public sealed class OverlayWindows : IDisposable
{
    private OverlayController? controller;

    public bool Failed { get; private set; }

    public void Add(OverlayNode node)
    {
        if (controller == null)
        {
            controller = new OverlayController();
            controller.EnableAsync().ContinueWith(t =>
            {
                if (t.Exception == null)
                    return;
                Failed = true;
                Plugin.Log.Error(t.Exception, "KamiToolKit could not open its windows.");
            });
        }
        controller.AddNode(node);
    }

    public void Remove(OverlayNode node) => controller?.RemoveNode(node);

    // After everything that uses it, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        try
        {
            controller?.Dispose();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Closing KamiToolKit's windows failed.");
        }
    }
}
