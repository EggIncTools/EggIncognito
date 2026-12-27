using EggIncognito.Models.Events;

namespace EggIncognito.Services.Predictions.Events;

public sealed class PeriodicLaneRule : IEventRule {
    public const int MinSamples = 3;
    public const int MaxDistinctGaps = 2;
    public const int MinGap = 14;
    public const int MaxGap = 56;
    public const double MinWeekdayShare = 0.9;
    private const double OverdueHazard = 0.5;

    private readonly DateOnly _anchor;
    private readonly double _duration;
    private readonly Func<DateOnly, bool>? _hostOn;
    private readonly IReadOnlyList<int> _gaps;

    private PeriodicLaneRule(
        string type, DayOfWeek weekday, DateOnly anchor, int period, IReadOnlyList<int> gaps, double duration,
        string? ridesOn, Func<DateOnly, bool>? hostOn, RuleEvidence evidence) {
        Type = type;
        Weekday = weekday;
        _anchor = anchor;
        PeriodDays = period;
        _gaps = gaps;
        _duration = duration;
        RidesOn = ridesOn;
        _hostOn = hostOn;
        Evidence = evidence;
        Key = $"period:{(int)weekday}:{type}";
    }

    public EventRuleKind Kind => EventRuleKind.Periodic;

    public string Key { get; }

    public string? Type { get; }

    public bool Ultra => false;

    public int PeriodDays { get; }

    public int Rank => 1;

    public DayOfWeek Weekday { get; }

    public string? RidesOn { get; }

    public RuleEvidence Evidence { get; }

    public static List<PeriodicLaneRule> Fit(
        EventHistory history, HashSet<(string Type, DayOfWeek Weekday)> claimed,
        IReadOnlyList<AlternatingLaneRule> alternations) {
        var rules = new List<PeriodicLaneRule>();
        var unclaimed = history.Standard.Where(o => !claimed.Contains((o.Type, o.Date.DayOfWeek))).ToList();
        var perType = unclaimed.GroupBy(o => o.Type, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        foreach (var group in unclaimed.GroupBy(o => (o.Type, o.Date.DayOfWeek))) {
            var occurrences = group.OrderBy(o => o.Start).ToList();
            if (occurrences.Count < MinWeekdayShare * perType[group.Key.Type]) continue;
            var dates = occurrences.Select(o => o.Date).Distinct().Order().ToList();
            if (dates.Count < MinSamples) continue;
            var gaps = new List<int>(dates.Count - 1);
            for (int i = 1; i < dates.Count; i++) gaps.Add(dates[i].DayNumber - dates[i - 1].DayNumber);
            if (gaps.Exists(g => g % WeekdayLaneRule.Period != 0 || g < MinGap)) continue;
            var distinct = gaps.Distinct().ToList();
            var host = alternations.FirstOrDefault(a => a.Weekday == group.Key.DayOfWeek
                                                        && a.Members.Any(m => a.MemberDates(m).IsSupersetOf(dates)));
            bool regular = distinct.Count <= MaxDistinctGaps && Switches(gaps) <= 1 && gaps.Max() <= MaxGap;
            if (host is null && !regular) continue;

            int period = gaps[^1];
            double meanGap = gaps.Average();
            int expected = (int)Math.Round((history.Last.DayNumber - history.First.DayNumber) / meanGap);
            string? ridesOn = host?.Members.First(m => host.MemberDates(m).IsSupersetOf(dates));
            Func<DateOnly, bool>? hostOn = host is null || ridesOn is null
                ? null
                : d => string.Equals(host.TypeOn(d), ridesOn, StringComparison.Ordinal);
            string before = distinct.Count > 1 ? $" ({string.Join(" and ", distinct.Where(g => g != period))} before)" : "";
            string riding = ridesOn is null ? "" : $", on {ridesOn} {RuleDates.Weekday(group.Key.DayOfWeek)}s";
            var evidence = new RuleEvidence(
                dates.Count, Math.Max(expected, dates.Count), occurrences[^1].Start,
                $"{RuleDates.Weekday(group.Key.DayOfWeek)}, every {period} days{before}{riding}, {dates.Count} observed");
            rules.Add(new PeriodicLaneRule(
                group.Key.Type, group.Key.DayOfWeek, dates[^1], period, gaps,
                RobustStats.Median(occurrences.Select(o => o.Duration).ToList()), ridesOn, hostOn, evidence));
            claimed.Add((group.Key.Type, group.Key.DayOfWeek));
        }

        return rules;
    }

    private static int Switches(List<int> gaps) {
        int switches = 0;
        for (int i = 1; i < gaps.Count; i++) {
            if (gaps[i] != gaps[i - 1]) switches++;
        }

        return switches;
    }

    public IEnumerable<DateOnly> Dates(double asOf, double horizonEnd) {
        for (var date = _anchor.AddDays(WeekdayLaneRule.Period);
             NoonEastern.SlotTime(date) < horizonEnd;
             date = date.AddDays(WeekdayLaneRule.Period)) {
            if (NoonEastern.SlotTime(date) >= asOf && (_hostOn is null || _hostOn(date))) yield return date;
        }
    }

    public double Duration(string type) => _duration;

    public IReadOnlyList<EventCandidate> Odds(DateOnly date, EventLedger ledger) {
        if (!ledger.LastDate.TryGetValue((Type!, false), out var last)) return [new EventCandidate(Type!, 1)];
        int since = date.DayNumber - last.DayNumber;
        int atOrAfter = _gaps.Count(g => g >= since);
        if (atOrAfter == 0) return [new EventCandidate(Type!, OverdueHazard / (_gaps.Count + 1))];
        double p = _gaps.Count(g => g == since) / (double)atOrAfter;
        return p > 0 ? [new EventCandidate(Type!, p)] : [];
    }
}
