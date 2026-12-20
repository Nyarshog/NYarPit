using System;
using System.IO;
using System.Linq;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace NYarPit;

// Only in the development copy: when does the game know how long the company's buffs and the chocobo still last? For the timers the owner wants
// (notes/auras-trackers.md). Writes a line to pluginConfigs\NYarPit\times-left.log when something changes, and every ten minutes. Only reads.
public sealed unsafe class TimesLeftLog : IDisposable
{
    private const int LookEveryMs = 1000, AnywayMs = 600_000;

    private long nextLook, nextAnyway;
    private string before = "";
    private uint sinceBefore;
    private float chocoboBefore;
    private bool failed;

    private static string FilePath => Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "times-left.log");

    public TimesLeftLog() => Plugin.Framework.Update += OnUpdate;

    public void Dispose() => Plugin.Framework.Update -= OnUpdate;

    private void OnUpdate(IFramework framework)
    {
        var now = Environment.TickCount64;
        if (failed || now < nextLook)
            return;
        nextLook = now + LookEveryMs;
        try
        {
            Look(now);
        }
        catch (Exception ex)
        {
            failed = true;
            Plugin.Log.Error(ex, "TimesLeftLog: stopped by an error.");
        }
    }

    private void Look(long now)
    {
        if (Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            if (before != "out")
                Write("not logged in, or loading");
            before = "out";
            return;
        }

        var agent = AgentFreeCompany.Instance();
        var ui = UIState.Instance();
        if (agent == null || ui == null)
            return;
        var times = agent->ActionTimeRemaining.TimeRemainingAtUpdate.ToArray();
        var since = agent->ActionTimeRemaining.TimeSinceUpdate;
        var chocobo = ui->Buddy.CompanionInfo.TimeLeft;
        var statuses = Plugin.DataManager.GetExcelSheet<Status>();
        var buffs = me.StatusList.Where(s => s.StatusId != 0 && statuses.GetRowOrDefault(s.StatusId) is { IsFcBuff: true }).Select(s => $"{s.StatusId}/{s.Param}");

        var state = $"company times {string.Join(" ", times)} | buffs {string.Join(" ", buffs)} | window {(agent->AgentInterface.IsAgentActive() ? "open" : "closed")} | chocobo {(chocobo > 0f ? "out" : "away")}";
        // Time that jumps: the game was told again, or the chocobo got more greens.
        if (state != before || since < sinceBefore || chocobo > chocoboBefore + 5f || now >= nextAnyway)
        {
            Write($"{state}, {chocobo:0} s | since update {since}");
            nextAnyway = now + AnywayMs;
        }
        (before, sinceBefore, chocoboBefore) = (state, since, chocobo);
    }

    private static void Write(string line) => File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
}
