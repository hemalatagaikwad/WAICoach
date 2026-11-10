namespace WaiCoach.Api.Entities;

/// <summary>
/// How a scenario is practiced. RolePlay is the training and HR meeting behavior.
/// Interview is used only when an admin sets that type on a scenario.
/// </summary>
public static class ScenarioPracticeTypes
{
    public const string RolePlay = "RolePlay";
    public const string Interview = "Interview";

    public static bool IsInterview(string? practiceType)
        => string.Equals(practiceType?.Trim(), Interview, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Blank stays RolePlay so existing clients and rows keep the current behavior.
    /// Returns null when the value is neither role play nor interview.
    /// </summary>
    public static string? Normalize(string? practiceType)
    {
        if (string.IsNullOrWhiteSpace(practiceType)
            || string.Equals(practiceType.Trim(), RolePlay, StringComparison.OrdinalIgnoreCase))
        {
            return RolePlay;
        }

        if (IsInterview(practiceType))
        {
            return Interview;
        }

        return null;
    }
}
