namespace Deslopify.Llm;

/// <summary>
/// One answer to one checklist item. Deliberately has no verdict, score or severity field:
/// there is nothing here for the UI to turn into a judgement, because the report is advisory
/// and contributes nothing to the SDI (SPEC §9.5).
/// </summary>
/// <param name="ItemId">The checklist item this answers, as the model reported it.</param>
/// <param name="ItemName">Resolved from the pack, or the raw id when the model invented one.</param>
/// <param name="IsKnownItem">False when the id matches no loaded item — shown, never dropped.</param>
public sealed record DiscourseObservation(
    string ItemId,
    string ItemName,
    string Text,
    IReadOnlyList<string> Citations,
    bool IsKnownItem = true);

public sealed record DiscourseReport(
    IReadOnlyList<DiscourseObservation> Observations,
    string ProviderName,
    string Model,
    string RawResponse);
