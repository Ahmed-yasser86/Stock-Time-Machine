using System.Text;

namespace StockTimeMachine;

// One definition of the "you are a historian, you know nothing after today"
// preamble every model prompt starts with. The containment rule varies per
// prompt, so callers may supply it, but the date line is never re-typed.
public static class PromptPreamble
{
    public const string NoOutsideKnowledge =
        "You know NOTHING that happened after this date. Never use outside knowledge.";

    public static StringBuilder Append(StringBuilder sb, DateOnly asOfDate)
    {
        sb.AppendLine($"You are a historical research assistant. Today is {asOfDate:yyyy-MM-dd}.");
        return sb;
    }

    public static StringBuilder AppendContainment(StringBuilder sb, DateOnly asOfDate, params string[] ruleLines)
    {
        Append(sb, asOfDate);
        if (ruleLines.Length == 0)
            sb.AppendLine(NoOutsideKnowledge);
        else
            foreach (var line in ruleLines)
                sb.AppendLine(line);
        return sb;
    }
}
