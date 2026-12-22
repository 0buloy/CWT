using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyWT.Rules
{
    public sealed class OracleLine
    {
        public string? Reference { get; set; }
        public string? TradingPartner { get; set; }
        /// <summary>Debit less credit.</summary>
        public decimal NetCwt { get; set; }
    }

    public sealed class SupportLine
    {
        public string? Reference { get; set; }
        public string ControlNumber { get; set; } = "";
        public decimal Cwt { get; set; }
        public ValidationStatus Validation { get; set; }
    }

    public enum ReconResult { Matched, AmountDifference, Pending2307, MissingReference, Reversed, NotInOracle }

    public sealed class ReconRow
    {
        public string Reference { get; set; } = "";
        public string? TradingPartner { get; set; }
        public decimal OracleCwt { get; set; }
        public decimal SupportCwt { get; set; }
        public decimal Difference => OracleCwt - SupportCwt;
        public ReconResult Result { get; set; }
        public List<string> ControlNumbers { get; set; } = new List<string>();
        /// <summary>FDS P6: uncollected 2307s and matched but provisional ones go to AR/AP.</summary>
        public bool NotifyArAp { get; set; }
    }

    public static class Reconciliation
    {
        public static List<ReconRow> Run(IEnumerable<OracleLine> oracle, IEnumerable<SupportLine> support, decimal tolerance = 0m)
        {
            var bySupport = support.Where(s => Key(s.Reference).Length > 0).GroupBy(s => Key(s.Reference)).ToDictionary(g => g.Key, g => g.ToList());
            var lines = oracle.ToList();
            var rows = lines.Where(o => Key(o.Reference).Length == 0)
                .Select(o => new ReconRow { TradingPartner = o.TradingPartner, OracleCwt = o.NetCwt, Result = ReconResult.MissingReference }).ToList();

            foreach (var g in lines.Where(o => Key(o.Reference).Length > 0).GroupBy(o => Key(o.Reference)))
            {
                bySupport.TryGetValue(g.Key, out var found);
                bySupport.Remove(g.Key);
                var row = Row(g.Key, found);
                row.TradingPartner = g.First().TradingPartner;
                row.OracleCwt = g.Sum(o => o.NetCwt);
                row.Result = found == null ? (row.OracleCwt == 0m ? ReconResult.Reversed : ReconResult.Pending2307)
                    : Math.Abs(row.Difference) <= tolerance ? ReconResult.Matched : ReconResult.AmountDifference;
                row.NotifyArAp = row.Result == ReconResult.Pending2307 || (row.Result == ReconResult.Matched && found!.Any(s => s.Validation != ValidationStatus.Valid));
                rows.Add(row);
            }
            foreach (var left in bySupport)
            {
                var row = Row(left.Key, left.Value);
                row.Result = ReconResult.NotInOracle;
                rows.Add(row);
            }
            return rows;
        }

        private static ReconRow Row(string key, List<SupportLine>? s) => new ReconRow
        {
            Reference = key, SupportCwt = s?.Sum(x => x.Cwt) ?? 0m,
            ControlNumbers = s?.Select(x => x.ControlNumber).Distinct().ToList() ?? new List<string>()
        };

        /// <summary>Reference numbers are compared without spaces or case.</summary>
        public static string Key(string? reference) => new string((reference ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
    }
}
