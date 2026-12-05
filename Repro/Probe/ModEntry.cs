using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;

namespace ReproProbe;

/// <summary>Logs whether the repro Content Patcher text was replaced by the I18n Overrider translation pack.</summary>
public class ModEntry : Mod
{
    /*********
    ** Constants
    *********/
    /// <summary>The translation key the repro CP pack writes into <c>Data/ExtraDialogue</c>.</summary>
    private const string ProbeKey = "ReproI18n_Probe";

    /// <summary>The event key prefix the repro CP pack writes into <c>Data/Events/Town</c>.</summary>
    private const string EventKeyPrefix = "ReproI18n_Event/";

    /// <summary>The marker every override value contains.</summary>
    private const string OverrideMarker = "OVERRIDE";

    /// <summary>Ticks to wait before testing, so Content Patcher finishes initializing (it hooks assets on its first update tick).</summary>
    private const int WarmupTicks = 60;

    /// <summary>Maximum number of attempts while an asset isn't available yet.</summary>
    private const int MaxAttempts = 20;


    /*********
    ** Fields
    *********/
    /// <summary>The number of update ticks seen so far.</summary>
    private int Ticks;

    /// <summary>The number of checks run so far.</summary>
    private int Attempts;

    /// <summary>Whether a definitive result was already reported.</summary>
    private bool Reported;


    /*********
    ** Public methods
    *********/
    /// <inheritdoc />
    public override void Entry(IModHelper helper)
    {
        helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
    }


    /*********
    ** Private methods
    *********/
    /// <summary>Run the check once the game is fully initialized, retrying only while an asset isn't ready.</summary>
    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (this.Reported || ++this.Ticks < WarmupTicks)
            return;

        if (this.Ticks % WarmupTicks != 0)
            return;

        this.Attempts++;

        CheckResult dialogue = this.CheckDialogue();
        CheckResult @event = this.CheckEvent();

        bool definitive = IsDefinitive(dialogue) && IsDefinitive(@event);
        if (definitive || this.Attempts >= MaxAttempts)
            this.Reported = true;
    }

    /// <summary>Check the <c>Data/ExtraDialogue</c> entry.</summary>
    private CheckResult CheckDialogue()
    {
        try
        {
            Dictionary<string, string> data = this.Helper.GameContent.Load<Dictionary<string, string>>("Data/ExtraDialogue");
            if (!data.TryGetValue(ProbeKey, out string? value))
            {
                this.WriteResult("dialogue", "NOT-FOUND", $"key '{ProbeKey}'");
                return CheckResult.NotFound;
            }

            return this.ReportValue("dialogue", value);
        }
        catch (Exception ex)
        {
            this.WriteResult("dialogue", "ERROR", ex.Message);
            return CheckResult.Error;
        }
    }

    /// <summary>Check the <c>Data/Events/Town</c> entry.</summary>
    private CheckResult CheckEvent()
    {
        try
        {
            Dictionary<string, string> data = this.Helper.GameContent.Load<Dictionary<string, string>>("Data/Events/Town");
            KeyValuePair<string, string> entry = data.FirstOrDefault(p => p.Key.StartsWith(EventKeyPrefix, StringComparison.Ordinal));
            if (entry.Key is null)
            {
                this.WriteResult("event", "NOT-FOUND", $"key '{EventKeyPrefix}*'");
                return CheckResult.NotFound;
            }

            return this.ReportValue("event", entry.Value);
        }
        catch (Exception ex)
        {
            this.WriteResult("event", "ERROR", ex.Message);
            return CheckResult.Error;
        }
    }

    /// <summary>Log one resolved value and whether it contains the override marker.</summary>
    /// <param name="kind">The asset kind being checked.</param>
    /// <param name="value">The resolved text.</param>
    private CheckResult ReportValue(string kind, string value)
    {
        bool ok = value.Contains(OverrideMarker, StringComparison.Ordinal);
        string result = ok ? "PASS" : "FAIL";
        string note = ok
            ? "Content Patcher's {{i18n}} lookup was replaced by the translation pack"
            : "Content Patcher returned its own text, so the override did not apply";

        this.Monitor.Log($"[Repro] kind={kind} result={result} value='{value}' ({note})", ok ? LogLevel.Info : LogLevel.Warn);
        this.WriteResult(kind, result, value);
        return ok ? CheckResult.Pass : CheckResult.Fail;
    }

    /// <summary>Append a result line to the mod folder, so the launcher script can read it without tailing SMAPI's log.</summary>
    /// <param name="kind">The asset kind being checked.</param>
    /// <param name="result">The test result.</param>
    /// <param name="detail">The value or error detail.</param>
    private void WriteResult(string kind, string result, string detail)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(this.Helper.DirectoryPath, "repro-result.txt"),
                $"{kind}|{result}|{detail}{Environment.NewLine}"
            );
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"[Repro] couldn't write repro-result.txt: {ex.Message}", LogLevel.Warn);
        }
    }

    /// <summary>Get whether a check produced a final answer (as opposed to a missing asset).</summary>
    private static bool IsDefinitive(CheckResult result)
    {
        return result is CheckResult.Pass or CheckResult.Fail;
    }


    /*********
    ** Nested types
    *********/
    /// <summary>The outcome of one asset check.</summary>
    private enum CheckResult
    {
        /// <summary>The asset or key wasn't available yet.</summary>
        NotFound,

        /// <summary>The asset couldn't be loaded.</summary>
        Error,

        /// <summary>The text was overridden.</summary>
        Pass,

        /// <summary>The text wasn't overridden.</summary>
        Fail
    }
}
