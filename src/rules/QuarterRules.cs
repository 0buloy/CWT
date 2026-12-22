using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyWT.Rules
{
    public readonly struct TaxQuarter : IEquatable<TaxQuarter>
    {
        public int Year { get; }
        public int Quarter { get; }
        public TaxQuarter(int year, int quarter)
        {
            if (quarter < 1 || quarter > 4) throw new RuleException("The quarter must be 1 to 4.");
            Year = year; Quarter = quarter;
        }
        public int EndMonth => Quarter * 3;
        public bool Equals(TaxQuarter o) => Year == o.Year && Quarter == o.Quarter;
        public override bool Equals(object? obj) => obj is TaxQuarter q && Equals(q);
        public override int GetHashCode() => Year * 10 + Quarter;
        public override string ToString() => $"Q{Quarter} {Year}";
    }

    public enum PeriodMatch { Any, CurrentYear, EarlierYear }

    /// <summary>One row of the Date Rule table. Dates are month * 100 + day, both ends included.</summary>
    public sealed class DateRule
    {
        public int From { get; }
        public int To { get; }
        public PeriodMatch Period { get; }
        public int Quarter { get; }
        public int YearOffset { get; }
        public DateRule(int from, int to, PeriodMatch period, int quarter, int yearOffset)
        { From = from; To = to; Period = period; Quarter = quarter; YearOffset = yearOffset; }

        internal bool Matches(int scan, bool currentYear) => scan >= From && scan <= To &&
            (Period == PeriodMatch.Any || (Period == PeriodMatch.CurrentYear) == currentYear);
    }

    public static class QuarterRules
    {
        public static readonly IReadOnlyList<DateRule> Default = new[]
        {
            new DateRule(101, 229, PeriodMatch.Any, 4, -1),
            new DateRule(301, 415, PeriodMatch.CurrentYear, 1, 0),
            new DateRule(301, 415, PeriodMatch.EarlierYear, 4, -1),
            new DateRule(416, 531, PeriodMatch.Any, 1, 0),
            new DateRule(601, 831, PeriodMatch.Any, 2, 0),
            new DateRule(901, 1130, PeriodMatch.Any, 3, 0),
            new DateRule(1201, 1231, PeriodMatch.Any, 4, 0)
        };

        public static TaxQuarter Assign(DateTime scanDate, DateTime periodFrom, IReadOnlyList<DateRule>? rules = null)
        {
            var key = scanDate.Month * 100 + scanDate.Day;
            var hits = (rules ?? Default).Where(r => r.Matches(key, periodFrom.Year >= scanDate.Year)).ToList();
            if (hits.Count != 1)
                throw new RuleException(hits.Count == 0 ? "No date rule covers this scan date." : "More than one date rule covers this scan date.");
            return new TaxQuarter(scanDate.Year + hits[0].YearOffset, hits[0].Quarter);
        }

        /// <summary>Run when an admin edits the table: each day needs exactly one rule.</summary>
        public static void EnsureComplete(IReadOnlyList<DateRule> rules)
        {
            for (var day = new DateTime(2028, 1, 1); day.Year == 2028; day = day.AddDays(1))
                foreach (var periodYear in new[] { 2027, 2028 })
                    try { Assign(day, new DateTime(periodYear, 1, 1), rules); }
                    catch (RuleException e) { throw new RuleException($"{e.Message} ({day:MMMM d})"); }
        }
    }
}
