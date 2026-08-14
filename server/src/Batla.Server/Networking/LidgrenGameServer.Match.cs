using System.Collections.Concurrent;
using System.Diagnostics;
using Batla.Server.Contracts;
using Batla.Server.Models;
using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private void StartMatchIfNeeded(RoomRuntime runtime)
    {
        if (runtime.MatchStarted)
        {
            return;
        }

        runtime.MatchStarted = true;
        runtime.MatchStartedAtServerSeconds = _gameClock.Elapsed.TotalSeconds;
        logger.LogInformation(
            "Started match timer for room {RoomId}, level {LevelId}, mode {GameMode}; duration {DurationSeconds:F0}s",
            runtime.RoomId,
            runtime.LevelId,
            runtime.GameMode,
            options.MatchDurationSeconds);
    }

    private void TickMatch(NetServer server)
    {
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            TickMatch(server, runtime);
        }
    }

    private void TickMatch(NetServer server, RoomRuntime runtime)
    {
        if (!runtime.MatchStarted)
        {
            return;
        }

        var now = _gameClock.Elapsed.TotalSeconds;
        var participants = _sessions
            .Where(pair =>
                pair.Value.IsInGame &&
                string.Equals(
                    pair.Value.RoomId,
                    runtime.RoomId,
                    StringComparison.Ordinal))
            .ToArray();
        if (!runtime.MatchEnded &&
            participants.Length > 0 &&
            now - runtime.MatchStartedAtServerSeconds >= options.MatchDurationSeconds)
        {
            FlushKothStateBeforeMatchEnd(server, runtime, now);
            runtime.MatchEnded = true;
            runtime.MatchDisconnectAtServerSeconds =
                now + options.EndGameDisconnectDelaySeconds;
            state.PreserveCompletedRoomForReplay(runtime.RoomId);
            PersistCombatResults(
                runtime,
                participants.Select(pair => pair.Value).ToArray());
            logger.LogInformation(
                "Ended match for room {RoomId}, level {LevelId}, mode {GameMode}; disconnecting clients in {DelaySeconds:F1}s",
                runtime.RoomId,
                runtime.LevelId,
                runtime.GameMode,
                options.EndGameDisconnectDelaySeconds);
            FlushHitRegistrationSummary(runtime, "match end");
        }

        if (!runtime.MatchEnded)
        {
            return;
        }

        foreach (var participant in participants.Where(pair => !pair.Value.EndGameSent))
        {
            var outgoing = server.CreateMessage(1);
            outgoing.Write((byte)NetFlag.EndGame);
            server.SendMessage(outgoing, participant.Key, NetDeliveryMethod.ReliableOrdered, 0);
            _sessions[participant.Key] = participant.Value with { EndGameSent = true };
        }

        if (now < runtime.MatchDisconnectAtServerSeconds)
        {
            return;
        }

        if (!runtime.MatchDisconnectIssued)
        {
            logger.LogInformation(
                "Disconnecting completed match for room {RoomId}, level {LevelId}, mode {GameMode}",
                runtime.RoomId,
                runtime.LevelId,
                runtime.GameMode);
            runtime.MatchDisconnectIssued = true;
        }

        foreach (var participant in participants)
        {
            if (participant.Key.Status == NetConnectionStatus.Connected)
            {
                participant.Key.Disconnect("Match complete");
            }
        }
    }

    private void PersistCombatResults(
        RoomRuntime runtime,
        IReadOnlyList<PlayerSession> participants)
    {
        var leadingKothTeam = runtime.GameMode == 4
            ? runtime.BlueScore > runtime.RedScore
                ? (byte)1
                : runtime.RedScore > runtime.BlueScore
                    ? (byte)2
                    : (byte)0
            : (byte)0;
        var ranked = participants
            .GroupBy(player => player.UserId, StringComparer.Ordinal)
            .Select(group => group
                .OrderByDescending(player => player.Frags)
                .ThenBy(player => player.Deaths)
                .ThenBy(player => player.NetworkId)
                .First())
            .OrderByDescending(player =>
                leadingKothTeam != 0 &&
                player.Team == leadingKothTeam)
            .ThenByDescending(player => player.Frags)
            .ThenBy(player => player.Deaths)
            .ThenBy(player => player.NetworkId)
            .ToArray();

        for (var index = 0; index < ranked.Length; index++)
        {
            var player = ranked[index];
            var result = new CombatResultSnapshot(
                index + 1,
                player.Frags,
                player.Deaths,
                RewardId: runtime.RewardId);
            state.SaveCombatResult(player.UserId, result);
        }
    }

}
