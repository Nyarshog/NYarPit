using System;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using LuminaBeastTribe = Lumina.Excel.Sheets.BeastTribe;
using LuminaItem = Lumina.Excel.Sheets.Item;
using LuminaTomestone = Lumina.Excel.Sheets.TomestonesItem;

namespace SamplePlugin;

// Reskin > Currency: the most you can have of a currency, the weekly cap, and the game's Currency window with the right tab.
public sealed unsafe class CurrencyInfo
{
    private const string Window = "Currency";
    // The window's own event for "another tab was chosen" (first value), the second is the tab. Read in the game's program file
    // (2026-12-16): the window sends exactly this when a tab is clicked, so the game changes the tab itself, we write nothing.
    private const int TabEvent = 12;
    private const int OpenTab = 0x52; // the game's number list in which the first one is the tab now
    private const int WaitMs = 3000;

    // From the same code (the agent's list of currencies, and which group each tab shows). Names checked in the Item sheet.
    private static readonly uint[] Common = [1, 20, 21, 22, 21072, 29];        // gil, company seals, ventures, MGP
    private static readonly uint[] Battle = [25, 36656, 27, 26533, 26807];     // wolf marks, trophy crystals, allied seals, sacks of nuts, bicolor gemstones
    private const byte BattleSpecial = 5;                                      // and these, whose item changes with patches
    private static readonly byte[] OtherSpecial = [1, 2, 3, 4, 6, 7];          // crafters' and gatherers' scrips
    private const uint SkybuildersScrip = 28063;
    private const int FirstExpansionOfLastTab = 5;

    private int? wanted;
    private long wantedUntil;
    private bool ready; // the window was ready one frame ago

    // 0 to 4, null: not in that window.
    public static int? TabOf(uint item)
    {
        if (Common.Contains(item))
            return 0;
        var currencies = CurrencyManager.Instance();
        if (Battle.Contains(item) || IsTomestone(item) || (currencies != null && currencies->GetItemIdBySpecialId(BattleSpecial) == item))
            return 1;
        if (item == SkybuildersScrip || (currencies != null && OtherSpecial.Any(s => CurrencyManager.Instance()->GetItemIdBySpecialId(s) == item)))
            return 2;
        foreach (var tribe in Plugin.DataManager.GetExcelSheet<LuminaBeastTribe>())
            if (tribe.CurrencyItem.RowId == item)
                return tribe.Expansion.RowId < FirstExpansionOfLastTab ? 3 : 4;
        return null;
    }

    private static bool IsTomestone(uint item)
        => Plugin.DataManager.GetExcelSheet<LuminaTomestone>().Any(t => t.Item.RowId == item && t.Tomestones.RowId != 0);

    // 0: no fixed maximum (normal items).
    public static int MostOf(uint item)
    {
        var inventory = InventoryManager.Instance();
        // Depends on your rank.
        if (item is >= 20 and <= 22 && inventory != null)
            return (int)inventory->GetMaxCompanySeals((byte)(item - 19));
        var currencies = CurrencyManager.Instance();
        if (currencies != null && currencies->HasItem(item) && currencies->GetItemMaxCount(item) is > 0 and var most)
            return (int)Math.Min(most, int.MaxValue);
        const uint currencyCategory = 100;
        if (Plugin.DataManager.GetExcelSheet<LuminaItem>().GetRowOrDefault(item) is not { } row)
            return 0;
        return row.ItemUICategory.RowId == currencyCategory || TabOf(item) != null ? (int)row.StackSize : 0;
    }

    // This week's, only for the tomestone that has a weekly cap.
    public static (int Now, int Cap)? WeekOf(uint item)
    {
        var inventory = InventoryManager.Instance();
        if (inventory == null || !Plugin.DataManager.GetExcelSheet<LuminaTomestone>().Any(t => t.Item.RowId == item && t.Tomestones.ValueNullable is { WeeklyLimit: > 0 }))
            return null;
        var cap = InventoryManager.GetLimitedTomestoneWeeklyLimit();
        return cap <= 0 ? null : (inventory->GetWeeklyAcquiredTomestoneCount(), cap);
    }

    // "641/2'000 (450/900)"
    public static string TextOf(int amount, int most, (int Now, int Cap)? week, CurrencySeparator separator)
    {
        string N(int number) => CurrencyDisplay.TextOf(number, separator);
        return N(amount) + (most > 0 ? $"/{N(most)}" : "") + (week is { } w ? $" ({N(w.Now)}/{N(w.Cap)})" : "");
    }

    // Opens the Currency window on the item's tab. Already open there: closes it, like the game's own button.
    public void Open(uint item)
    {
        var agent = Agent();
        if (agent == null)
            return;
        var tab = TabOf(item);
        wanted = null;
        if (!agent->IsAgentActive())
            agent->Show();
        else if (tab == null || tab == TabNow())
        {
            agent->Hide();
            return;
        }
        if (tab == null)
            return;
        (wanted, wantedUntil, ready) = (tab, Environment.TickCount64 + WaitMs, false);
    }

    // Every frame: the tab can only be chosen once the window is there.
    public void Update()
    {
        if (wanted is not { } tab)
            return;
        if (Environment.TickCount64 > wantedUntil)
        {
            wanted = null;
            return;
        }
        var agent = Agent();
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Window).Address;
        if (agent == null || addon == null || !agent->IsAgentActive() || !addon->IsVisible || !addon->IsReady)
        {
            ready = false;
            return;
        }
        // The window picks its own tab while it opens: ours comes one frame later.
        if (!ready)
        {
            ready = true;
            return;
        }
        wanted = null;
        if (TabNow() == tab)
            return;
        var values = stackalloc AtkValue[2];
        values[0] = default;
        values[1] = default;
        values[0].SetInt(TabEvent);
        values[1].SetInt(tab);
        addon->FireCallback(2, values);
    }

    private static AgentInterface* Agent()
    {
        var module = AgentModule.Instance();
        return module == null ? null : module->GetAgentByInternalId(AgentId.Currency);
    }

    private static int TabNow()
    {
        var stage = AtkStage.Instance();
        var numbers = stage == null ? null : stage->GetNumberArrayData((NumberArrayType)OpenTab);
        return numbers == null || numbers->IntArray == null || numbers->AtkArrayData.Size < 1 ? -1 : numbers->IntArray[0];
    }
}
