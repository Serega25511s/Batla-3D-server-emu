namespace Batla.Server.Models;

public sealed record CombatResultSnapshot(
    int Placement,
    short Frags,
    short Deaths,
    long ExperienceEarned = 0,
    long QuestPaperclips = 0,
    long AchievementPaperclips = 0,
    long LevelPaperclips = 0,
    long CombatPaperclips = 0,
    string RewardId = "")
{
    public static CombatResultSnapshot Empty { get; } = new(1, 0, 0);
}
