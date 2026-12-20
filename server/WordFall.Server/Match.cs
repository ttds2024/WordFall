using System.Diagnostics;
using WordFall.Server.Persistence;

namespace WordFall.Server;

public interface IPlayer
{
    string Name { get; set; }
    string? Avatar { get; set; }
    string PlayerId { get; }
    string Provider { get; }
    void Send(ServerMessage message);
}

/// <summary>A live two-player round whose Elo ledger is persisted in the provider's own database.</summary>
public sealed class Match
{
    private readonly System.Threading.Lock gate = new();
    private readonly MatchState state;
    private readonly IPlayer[] players;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource timer = new();
    private readonly Action<Match>? onEnd;
    private readonly IProviderRatingRepository ratings;
    private readonly ILogger logger;
    private readonly string provider;
    private readonly string matchId = Guid.NewGuid().ToString("N");
    private bool over;

    public Match(IPlayer first, IPlayer second, MatchState state, string provider,
        IProviderRatingRepository ratings, Action<Match>? onEnd = null, ILogger? logger = null)
    {
        if (!string.Equals(first.Provider, second.Provider, StringComparison.Ordinal) ||
            !string.Equals(first.Provider, provider, StringComparison.Ordinal))
            throw new InvalidOperationException("A match cannot contain players from different providers.");
        players = [first, second];
        this.state = state;
        this.provider = provider;
        this.ratings = ratings;
        this.onEnd = onEnd;
        this.logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    }

    public bool Over { get { lock (gate) return over; } }
    public IReadOnlyList<IPlayer> Players => players;

    public void Start(int durationMs = MatchState.RoundMs)
    {
        for (var seat = 0; seat < 2; seat++)
            players[seat].Send(new StartMessage(state.Seed, state.Lang, durationMs,
                players[1 - seat].Name, players[1 - seat].Avatar, state.Stars[seat]));
        _ = EndAfter(durationMs);
    }

    private async Task EndAfter(int durationMs)
    {
        try { await Task.Delay(durationMs, timer.Token); }
        catch (OperationCanceledException) { return; }
        await EndAsync("time");
    }

    public void Handle(IPlayer player, ClientMessage message)
    {
        lock (gate)
        {
            var seat = Array.IndexOf(players, player);
            if (over || seat < 0) return;
            var other = players[1 - seat];
            var elapsed = clock.Elapsed.TotalMilliseconds;
            switch (message.Type)
            {
                case "pick":
                    other.Send(new PickMessage((message.Tiles ?? []).OfType<int>()
                        .Take(MatchState.MaxWordLength).ToArray()));
                    break;
                case "star" when message.Tile is int tile:
                    var star = state.TakeStar(seat, tile, elapsed);
                    if (star != Rejection.None) { player.Send(new RejectedMessage(null, Reason(star))); break; }
                    player.Send(new StarMessage("you", tile, state.Stars[seat]));
                    other.Send(new StarMessage("opponent", tile, state.Stars[1 - seat]));
                    break;
                case "hat" when message.Hat is int hat && message.Tiles is not null:
                    var changed = message.Tiles.OfType<int>().ToArray();
                    if (changed.Length == message.Tiles.Length && state.CastHat(seat, hat, changed, elapsed))
                        other.Send(new HatMessage(changed));
                    break;
                case "word" when message.Tiles is not null && message.Word is not null:
                    var result = state.ClaimWord(seat, message.Tiles, message.Word, elapsed);
                    if (result.Rejection != Rejection.None)
                    { player.Send(new RejectedMessage(message.Id, Reason(result.Rejection))); break; }
                    var tiles = result.Tiles ?? [];
                    player.Send(new ClaimedMessage("you", message.Id, result.Word, tiles, result.Points,
                        result.BonusPoints, state.Scores[seat], state.Scores[1 - seat], state.Stars[seat]));
                    other.Send(new ClaimedMessage("opponent", null, result.Word, tiles, result.Points,
                        result.BonusPoints, state.Scores[1 - seat], state.Scores[seat], state.Stars[1 - seat]));
                    break;
                case "leave":
                    Leave(player);
                    break;
            }
        }
    }

    public void Leave(IPlayer player)
    {
        int winner;
        lock (gate)
        {
            if (over) return;
            var seat = Array.IndexOf(players, player);
            if (seat < 0) return;
            over = true;
            timer.Cancel();
            winner = 1 - seat;
        }
        _ = CompleteAsync("left", winner, winner);
    }

    private async Task EndAsync(string reason)
    {
        int winner;
        lock (gate)
        {
            if (over) return;
            over = true;
            winner = state.Scores[0] == state.Scores[1] ? -1 :
                state.Scores[0] > state.Scores[1] ? 0 : 1;
        }
        await CompleteAsync(reason, winner, null);
    }

    private async Task CompleteAsync(string reason, int winnerSeat, int? onlyNotifySeat)
    {
        try
        {
            var update = await ratings.RecordMatchAsync(provider, state.Lang, matchId,
                players[0].PlayerId, players[0].Name,
                players[1].PlayerId, players[1].Name,
                winnerSeat, CancellationToken.None);

            for (var seat = 0; seat < 2; seat++)
            {
                if (onlyNotifySeat is not null && seat != onlyNotifySeat.Value) continue;
                players[seat].Send(new EndMessage(
                    state.Scores[seat], state.Scores[1 - seat], reason,
                    seat == 0 ? update.First.Rating : update.Second.Rating,
                    seat == 0 ? update.FirstDelta : update.SecondDelta));
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not persist {Provider} match {MatchId}", provider, matchId);
            foreach (var player in players)
                player.Send(new ErrorMessage("ratingUnavailable"));
        }
        finally
        {
            onEnd?.Invoke(this);
            timer.Dispose();
        }
    }

    private static string Reason(Rejection rejection) => rejection switch
    {
        Rejection.Taken => "taken",
        Rejection.Used => "used",
        Rejection.Full => "full",
        _ => "invalid",
    };
}
