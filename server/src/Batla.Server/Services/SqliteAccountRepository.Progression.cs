using Batla.Server.Models;
using Microsoft.Data.Sqlite;

namespace Batla.Server.Services;

public sealed partial class SqliteAccountRepository
{
    public CombatResultSnapshot GetCombatResult(string? userId)
    {
        var normalizedUserId = NormalizeUserId(userId);
        if (normalizedUserId is null)
        {
            return CombatResultSnapshot.Empty;
        }

        using var connection = OpenConnection();
        using var command = CreateCommand(
            connection,
            transaction: null,
            """
            SELECT result.placement, result.frags, result.deaths,
                   result.experience_earned,
                   result.quest_paperclips,
                   result.achievement_paperclips,
                   result.level_paperclips,
                   result.combat_paperclips
            FROM combat_results AS result
            INNER JOIN accounts AS account ON account.id = result.account_id
            WHERE account.uid = $uid;
            """);
        command.Parameters.AddWithValue("$uid", normalizedUserId);
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new CombatResultSnapshot(
                reader.GetInt32(0),
                checked((short)reader.GetInt32(1)),
                checked((short)reader.GetInt32(2)),
                reader.GetInt64(3),
                reader.GetInt64(4),
                reader.GetInt64(5),
                reader.GetInt64(6),
                reader.GetInt64(7))
            : CombatResultSnapshot.Empty;
    }

    public void SaveCombatResult(
        string userId,
        CombatResultSnapshot result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var normalizedUserId = RequireUserId(userId);
        if (string.IsNullOrWhiteSpace(result.RewardId) ||
            result.RewardId.Length > 128)
        {
            throw new ArgumentException(
                "A bounded, non-empty match reward ID is required.",
                nameof(result));
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        var account = ReadAccountState(connection, transaction, normalizedUserId)
            ?? throw new KeyNotFoundException(
                $"Account '{normalizedUserId}' does not exist.");

        using (var claimReward = CreateCommand(
                   connection,
                   transaction,
                   """
                   INSERT OR IGNORE INTO match_reward_ledger(
                       reward_id, account_id, rewarded_utc)
                   VALUES($reward_id, $account_id, unixepoch());
                   """))
        {
            claimReward.Parameters.AddWithValue(
                "$reward_id",
                result.RewardId.Trim());
            claimReward.Parameters.AddWithValue("$account_id", account.Id);
            if (claimReward.ExecuteNonQuery() != 1)
            {
                transaction.Rollback();
                return;
            }
        }

        var rewardedFrags = Math.Max(0, (int)result.Frags);
        var premium = GetPremiumEffects(normalizedUserId);
        var baseExperienceReward = checked(
            _options.Economy.MatchBaseExperience +
            rewardedFrags * _options.Economy.ExperiencePerFrag +
            (result.Placement == 1
                ? _options.Economy.FirstPlaceExperience
                : 0));
        var experienceReward = checked((long)Math.Round(
            baseExperienceReward * premium.ExperienceMultiplier));
        var goldReward = checked(
            _options.Economy.MatchBaseGold +
            rewardedFrags * _options.Economy.GoldPerFrag);
        var newExperience = checked(account.Experience + experienceReward);
        var newGold = checked(account.Gold + goldReward);
        var calculatedLevel = checked(
            1 + (int)Math.Min(
                int.MaxValue - 1L,
                newExperience / _options.Economy.ExperiencePerLevel));
        var newLevel = Math.Max(account.Level, calculatedLevel);
        var levelsGained = Math.Max(0, newLevel - account.Level);
        var combatPaperclipReward = checked(
            (long)_options.Economy.MatchBasePaperclips +
            (long)rewardedFrags * _options.Economy.PaperclipsPerFrag +
            (result.Placement == 1
                ? _options.Economy.FirstPlacePaperclips
                : 0));
        var levelPaperclipReward = checked(
            (long)levelsGained *
            _options.Economy.PaperclipsPerLevelGained);
        var totalPaperclipReward = checked(
            combatPaperclipReward +
            levelPaperclipReward);
        var newDiamonds = checked(
            account.Diamonds +
            totalPaperclipReward);

        using (var saveResult = CreateCommand(
                   connection,
                   transaction,
                   """
                   INSERT INTO combat_results(
                       account_id, placement, frags, deaths,
                       experience_earned, quest_paperclips,
                       achievement_paperclips, level_paperclips,
                       combat_paperclips, updated_utc)
                   VALUES(
                       $account_id, $placement, $frags, $deaths,
                       $experience_earned, 0, 0, $level_paperclips,
                       $combat_paperclips, unixepoch())
                   ON CONFLICT(account_id) DO UPDATE SET
                       placement = excluded.placement,
                       frags = excluded.frags,
                       deaths = excluded.deaths,
                       experience_earned = excluded.experience_earned,
                       quest_paperclips = excluded.quest_paperclips,
                       achievement_paperclips = excluded.achievement_paperclips,
                       level_paperclips = excluded.level_paperclips,
                       combat_paperclips = excluded.combat_paperclips,
                       updated_utc = excluded.updated_utc;
                   """))
        {
            saveResult.Parameters.AddWithValue("$account_id", account.Id);
            saveResult.Parameters.AddWithValue("$placement", result.Placement);
            saveResult.Parameters.AddWithValue("$frags", result.Frags);
            saveResult.Parameters.AddWithValue("$deaths", result.Deaths);
            saveResult.Parameters.AddWithValue(
                "$experience_earned",
                experienceReward);
            saveResult.Parameters.AddWithValue(
                "$level_paperclips",
                levelPaperclipReward);
            saveResult.Parameters.AddWithValue(
                "$combat_paperclips",
                combatPaperclipReward);
            saveResult.ExecuteNonQuery();
        }

        using (var saveHistory = CreateCommand(
                   connection,
                   transaction,
                   """
                   INSERT INTO match_history(
                       reward_id, account_id, placement, frags, deaths,
                       experience_earned, paperclips_earned, recorded_utc)
                   VALUES(
                       $reward_id, $account_id, $placement, $frags, $deaths,
                       $experience_earned, $paperclips_earned, unixepoch())
                   ON CONFLICT(reward_id, account_id) DO NOTHING;
                   """))
        {
            saveHistory.Parameters.AddWithValue("$reward_id", result.RewardId);
            saveHistory.Parameters.AddWithValue("$account_id", account.Id);
            saveHistory.Parameters.AddWithValue("$placement", result.Placement);
            saveHistory.Parameters.AddWithValue("$frags", result.Frags);
            saveHistory.Parameters.AddWithValue("$deaths", result.Deaths);
            saveHistory.Parameters.AddWithValue(
                "$experience_earned",
                experienceReward);
            saveHistory.Parameters.AddWithValue(
                "$paperclips_earned",
                totalPaperclipReward);
            saveHistory.ExecuteNonQuery();
        }

        using (var rewardAccount = CreateCommand(
                   connection,
                   transaction,
                   """
                   UPDATE accounts
                   SET level = $level,
                       experience = $experience,
                       gold = $gold,
                       diamonds = $diamonds,
                       updated_utc = unixepoch()
                   WHERE id = $account_id;
                   """))
        {
            rewardAccount.Parameters.AddWithValue("$level", newLevel);
            rewardAccount.Parameters.AddWithValue("$experience", newExperience);
            rewardAccount.Parameters.AddWithValue("$gold", newGold);
            rewardAccount.Parameters.AddWithValue("$diamonds", newDiamonds);
            rewardAccount.Parameters.AddWithValue("$account_id", account.Id);
            rewardAccount.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void Credit(string userId, long gold, long diamonds)
    {
        if (gold < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(gold),
                "Credit amount cannot be negative.");
        }

        if (diamonds < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(diamonds),
                "Credit amount cannot be negative.");
        }

        var normalizedUserId = RequireUserId(userId);
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        var account = ReadAccountState(connection, transaction, normalizedUserId)
            ?? throw new KeyNotFoundException(
                $"Account '{normalizedUserId}' does not exist.");
        var newGold = checked(account.Gold + gold);
        var newDiamonds = checked(account.Diamonds + diamonds);

        using var command = CreateCommand(
            connection,
            transaction,
            """
            UPDATE accounts
            SET gold = $gold,
                diamonds = $diamonds,
                updated_utc = unixepoch()
            WHERE id = $account_id;
            """);
        command.Parameters.AddWithValue("$gold", newGold);
        command.Parameters.AddWithValue("$diamonds", newDiamonds);
        command.Parameters.AddWithValue("$account_id", account.Id);
        command.ExecuteNonQuery();
        transaction.Commit();
    }
}
