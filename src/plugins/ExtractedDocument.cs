using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using EasyWT.Rules;

namespace EasyWT.Plugins
{
    [DataContract] public sealed class SignatoryJson
    {
        [DataMember(Name = "signed")] public bool Signed; [DataMember(Name = "name")] public string? Name;
        [DataMember(Name = "title")] public string? Title; [DataMember(Name = "tin")] public string? Tin;
        public Signatory ToRules() => new Signatory { Signed = Signed, Name = Name, Title = Title, Tin = Tin };
    }
    [DataContract] public sealed class IncomeLineJson
    {
        [DataMember(Name = "nature")] public string? Nature; [DataMember(Name = "atc")] public string? Atc;
        [DataMember(Name = "month1")] public decimal? Month1; [DataMember(Name = "month2")] public decimal? Month2; [DataMember(Name = "month3")] public decimal? Month3;
        [DataMember(Name = "total")] public decimal Total; [DataMember(Name = "taxWithheld")] public decimal TaxWithheld;
    }
    /// <summary>Sent by the intake flow after AI extraction, and by the app after a correction. Dates are yyyy-MM-dd.</summary>
    [DataContract] public sealed class CertificateJson
    {
        [DataMember(Name = "periodFrom")] public string? PeriodFrom; [DataMember(Name = "periodTo")] public string? PeriodTo;
        [DataMember(Name = "payeeTin")] public string? PayeeTin; [DataMember(Name = "payeeName")] public string? PayeeName;
        [DataMember(Name = "payeeAddress")] public string? PayeeAddress; [DataMember(Name = "payeeZip")] public string? PayeeZip;
        [DataMember(Name = "payorTin")] public string? PayorTin; [DataMember(Name = "payorName")] public string? PayorName;
        [DataMember(Name = "payorAddress")] public string? PayorAddress; [DataMember(Name = "payorZip")] public string? PayorZip;
        [DataMember(Name = "payorSignatory")] public SignatoryJson? PayorSignatory; [DataMember(Name = "payeeSignatory")] public SignatoryJson? PayeeSignatory;
        [DataMember(Name = "lines")] public List<IncomeLineJson>? Lines;
        /// <summary>Lowest field confidence, 0 to 1. Missing counts as 0, so a person looks at it.</summary>
        [DataMember(Name = "confidence")] public decimal Confidence;

        public CertificateData ToRules(DateTime scanDate) => new CertificateData
        {
            ScanDate = scanDate, PeriodFrom = Json.Date(PeriodFrom), PeriodTo = Json.Date(PeriodTo),
            PayeeTin = PayeeTin, PayeeName = PayeeName, PayeeAddress = PayeeAddress, PayeeZip = PayeeZip,
            PayorTin = PayorTin, PayorName = PayorName, PayorAddress = PayorAddress, PayorZip = PayorZip,
            PayorSignatory = PayorSignatory?.ToRules() ?? new Signatory(), PayeeSignatory = PayeeSignatory?.ToRules() ?? new Signatory(), Confidence = Confidence,
            Lines = (Lines ?? new List<IncomeLineJson>()).Select(l => new IncomeLine { Nature = l.Nature, AtcCode = l.Atc, Month1 = l.Month1, Month2 = l.Month2, Month3 = l.Month3, Total = l.Total, TaxWithheld = l.TaxWithheld }).ToList()
        };
    }
    [DataContract] public sealed class SupportLineJson
    {
        [DataMember(Name = "reference")] public string? Reference; [DataMember(Name = "refDate")] public string? RefDate;
        [DataMember(Name = "taxBase")] public decimal TaxBase; [DataMember(Name = "vat")] public decimal Vat; [DataMember(Name = "cwt")] public decimal Cwt;
    }
    [DataContract] public sealed class SupportFormJson
    {
        [DataMember(Name = "payorName")] public string? PayorName; [DataMember(Name = "payorTin")] public string? PayorTin;
        [DataMember(Name = "lines")] public List<SupportLineJson>? Lines;
    }

    public static class Json
    {
        public static T Parse<T>(string text) where T : class
        {
            try { using (var s = new MemoryStream(Encoding.UTF8.GetBytes(text))) return (T?)new DataContractJsonSerializer(typeof(T)).ReadObject(s) ?? throw new RuleException("The document data is empty."); }
            catch (Exception e) when (e is SerializationException || e is FormatException || e is OverflowException) { throw new RuleException("The document data could not be read."); }
        }
        public static string Write<T>(T value) where T : class
        { using (var s = new MemoryStream()) { new DataContractJsonSerializer(typeof(T)).WriteObject(s, value); return Encoding.UTF8.GetString(s.ToArray()); } }
        /// <summary>An unreadable date becomes null, which validation reports.</summary>
        public static DateTime? Date(string? s) => DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateTime?)null;
    }
}
