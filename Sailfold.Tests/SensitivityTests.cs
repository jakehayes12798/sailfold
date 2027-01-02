using System.Text.Json;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>ADR-0006: which record content is classed sensitive automatically. All synthetic.</summary>
public class SensitivityRulesTests
{
    private const string Icd = "http://hl7.org/fhir/sid/icd-10-cm";
    private const string Snomed = "http://snomed.info/sct";
    private const string Loinc = "http://loinc.org";
    private const string Icd9 = "http://hl7.org/fhir/sid/icd-9-cm";

    private const string Cpt = "http://www.ama-assn.org/go/cpt";
    private const string RxNorm = "http://www.nlm.nih.gov/research/umls/rxnorm";

    private static bool Sensitive(string type, string json)
    {
        using var parsed = JsonDocument.Parse(json);
        return SensitivityRules.IsSensitive(type, parsed.RootElement);
    }

    private static string Coded(string system, string code) =>
        $$"""{"system":"{{system}}","code":"{{code}}"}""";

    /// <summary>Each category is recognised from its codes alone.</summary>
    /// <param name="system">Coding system.</param>
    /// <param name="code">Coded value.</param>
    /// <param name="expected">Whether it is sensitive.</param>
    [Theory]
    [InlineData(Icd, "F32.9", true)]
    [InlineData(Icd, "O09.90", true)]
    [InlineData(Icd, "Z34.90", true)]
    [InlineData(Icd, "Z30.011", true)]
    [InlineData(Icd, "Z14.1", true)]
    [InlineData(Icd, "Z15.01", true)]
    [InlineData(Icd, "B20", true)]
    [InlineData(Icd, "R45.851", true)]
    [InlineData(Icd, "I10", false)]
    [InlineData(Icd, "R75", true)]
    [InlineData(Icd, "Z13.71", true)]
    [InlineData(Icd, "T39.1X2A", true)]
    [InlineData(Icd, "T58.02XA", true)]
    [InlineData(Icd, "X78.1XXA", true)]
    [InlineData(Icd, "T39.1X1A", false)]
    [InlineData(Icd, "R78.81", false)]
    [InlineData("http://hl7.org/fhir/sid/icd-10-pcs", "F00Z1ZZ", false)]
    [InlineData(Snomed, "370143000", true)]
    [InlineData(Snomed, "77386006", true)]
    [InlineData(Snomed, "38341003", false)]
    [InlineData(Loinc, "56888-1", true)]
    [InlineData(Loinc, "2106-3", true)]
    [InlineData(Loinc, "8480-6", false)]
    [InlineData(Icd, "Z84.81", true)]
    [InlineData(Icd, "Z97.5", true)]
    [InlineData(Icd, "Z98.51", true)]
    [InlineData(Icd, "B97.35", true)]
    [InlineData(Icd, "B97.89", false)]
    [InlineData(Icd, "Z98.890", false)]
    [InlineData(Icd9, "296.20", true)]
    [InlineData(Icd9, "29620", true)]
    [InlineData(Icd9, "311", true)]
    [InlineData(Icd9, "401.9", false)]
    [InlineData(Icd9, "30.1", false)]
    [InlineData(Icd9, "E950.0", true)]
    [InlineData(Icd9, "E953.0", true)]
    [InlineData(Icd9, "E954", true)]
    [InlineData(Icd9, "E958.8", true)]
    [InlineData(Icd9, "E959", true)]
    [InlineData(Icd9, "E9500", true)]
    [InlineData(Icd9, "V62.84", true)]
    [InlineData(Icd9, "V11.0", true)]
    [InlineData(Icd9, "V11.3", true)]
    [InlineData(Icd9, "V17.0", true)]
    [InlineData(Icd9, "V18.4", true)]
    [InlineData(Icd9, "V65.42", true)]
    [InlineData(Icd9, "790.3", true)]
    [InlineData(Icd9, "796.0", true)]
    [InlineData(Icd9, "63.70", true)]
    [InlineData(Icd9, "63.71", true)]
    [InlineData(Icd9, "63.73", true)]
    [InlineData(Icd9, "66.21", true)]
    [InlineData(Icd9, "66.29", true)]
    [InlineData(Icd9, "66.32", true)]
    [InlineData(Icd9, "66.39", true)]
    [InlineData(Icd9, "E960.0", false)]
    [InlineData(Icd9, "E849.0", false)]
    [InlineData(Icd9, "V62.89", false)]
    [InlineData(Icd9, "V12.0", false)]
    [InlineData(Icd9, "790.2", false)]
    [InlineData(Icd9, "796.2", false)]
    [InlineData(Icd9, "63.6", false)]
    [InlineData(Icd9, "63.82", false)]
    [InlineData(Icd9, "66.4", false)]
    [InlineData(Icd9, "66.79", false)]
    [InlineData("urn:oid:2.16.840.1.113883.6.104", "63.73", true)]
    [InlineData("urn:oid:2.16.840.1.113883.6.104", "66.32", true)]
    [InlineData("urn:oid:2.16.840.1.113883.6.104", "45.13", false)]
    [InlineData(Icd, "R45.851", true)]
    [InlineData(Icd, "R45.88", true)]
    [InlineData(Icd, "Z91.51", true)]
    [InlineData(Icd, "Z91.52", true)]
    [InlineData(Icd, "T14.91XA", true)]
    [InlineData(Icd, "X71.0XXA", true)]
    [InlineData(Icd, "X83.8XXA", true)]
    [InlineData(Icd, "Z86.51", true)]
    [InlineData(Icd, "Z86.59", true)]
    [InlineData(Icd, "Z81.1", true)]
    [InlineData(Icd, "Z71.41", true)]
    [InlineData(Icd, "Z71.51", true)]
    [InlineData(Icd, "R78.1", true)]
    [InlineData(Icd, "R45.89", false)]
    [InlineData(Icd, "Z86.79", false)]
    [InlineData(Icd, "X99.9XXA", false)]
    [InlineData(Icd9, "630", true)]
    [InlineData(Icd9, "679.00", true)]
    [InlineData(Icd9, "606.0", true)]
    [InlineData(Icd9, "628.0", true)]
    [InlineData(Icd9, "629.81", true)]
    [InlineData(Icd9, "V22.0", true)]
    [InlineData(Icd9, "V23.0", true)]
    [InlineData(Icd9, "V24.0", true)]
    [InlineData(Icd9, "V25.01", true)]
    [InlineData(Icd9, "V26.21", true)]
    [InlineData(Icd9, "V27.1", true)]
    [InlineData(Icd9, "V28.4", true)]
    [InlineData(Icd9, "V45.51", true)]
    [InlineData(Icd9, "V61.5", true)]
    [InlineData(Icd9, "V61.6", true)]
    [InlineData(Icd9, "V61.7", true)]
    [InlineData(Icd9, "V72.40", true)]
    [InlineData(Icd9, "V91.02", true)]
    [InlineData(Icd9, "63300", true)]
    [InlineData(Icd9, "042", true)]
    [InlineData(Icd9, "079.53", true)]
    [InlineData(Icd9, "795.71", true)]
    [InlineData(Icd9, "V08", true)]
    [InlineData(Icd9, "V65.44", true)]
    [InlineData(Icd9, "090.0", true)]
    [InlineData(Icd9, "099.0", true)]
    [InlineData(Icd9, "054.10", true)]
    [InlineData(Icd9, "05410", true)]
    [InlineData(Icd9, "078.11", true)]
    [InlineData(Icd9, "131.00", true)]
    [InlineData(Icd9, "079.4", true)]
    [InlineData(Icd9, "795.05", true)]
    [InlineData(Icd9, "795.15", true)]
    [InlineData(Icd9, "796.75", true)]
    [InlineData(Icd9, "V74.5", true)]
    [InlineData(Icd9, "V01.6", true)]
    [InlineData(Icd9, "V69.2", true)]
    [InlineData(Icd9, "V02.7", true)]
    [InlineData(Icd9, "V02.8", true)]
    [InlineData(Icd9, "758.0", true)]
    [InlineData(Icd9, "V83.81", true)]
    [InlineData(Icd9, "V84.01", true)]
    [InlineData(Icd9, "V18.9", true)]
    [InlineData(Icd9, "V82.71", true)]
    [InlineData(Icd9, "V82.79", true)]
    [InlineData(Icd9, "v25.01", true)]
    [InlineData(Icd9, "680.0", false)]
    [InlineData(Icd9, "629.0", false)]
    [InlineData(Icd9, "054.9", false)]
    [InlineData(Icd9, "078.12", false)]
    [InlineData(Icd9, "079.99", false)]
    [InlineData(Icd9, "795.00", false)]
    [InlineData(Icd9, "V70.0", false)]
    [InlineData(Icd9, "V18.0", false)]
    [InlineData(Icd9, "V82.81", false)]
    [InlineData(Icd9, "V45.01", false)]
    [InlineData(Icd9, "V61.20", false)]
    [InlineData(Icd9, "63.0", false)]
    [InlineData("urn:oid:2.16.840.1.113883.6.90", "F32.9", true)]
    [InlineData("urn:oid:2.16.840.1.113883.6.3", "F32.9", true)]
    [InlineData("urn:oid:2.16.840.1.113883.6.103", "296.20", true)]
    [InlineData("urn:oid:2.16.840.1.113883.6.96", "370143000", true)]
    [InlineData("urn:oid:2.16.840.1.113883.6.1", "56888-1", true)]
    [InlineData("urn:oid:2.16.840.1.113883.6.90", "I10", false)]
    [InlineData("urn:oid:2.16.840.1.113883.6.4", "F00Z1ZZ", false)]
    [InlineData(Icd, "T40.1X1A", true)]
    [InlineData(Icd, "T40.2X1A", true)]
    [InlineData(Icd, "T43.621A", true)]
    [InlineData(Icd, "T51.0X1A", true)]
    [InlineData(Icd, "E24.4", true)]
    [InlineData(Icd, "G31.2", true)]
    [InlineData(Icd, "G62.1", true)]
    [InlineData(Icd, "G72.1", true)]
    [InlineData(Icd, "I42.6", true)]
    [InlineData(Icd, "K29.20", true)]
    [InlineData(Icd, "K70.30", true)]
    [InlineData(Icd, "K85.20", true)]
    [InlineData(Icd, "K86.0", true)]
    [InlineData(Icd, "Q86.0", true)]
    [InlineData(Icd, "P04.3", true)]
    [InlineData(Icd, "P04.49", true)]
    [InlineData(Icd, "P96.1", true)]
    [InlineData(Icd, "Z64.0", true)]
    [InlineData(Icd, "Z64.1", true)]
    [InlineData(Icd, "Z87.51", true)]
    [InlineData(Icd, "Z87.59", true)]
    [InlineData(Icd, "T39.011A", false)]
    [InlineData(Icd, "T51.1X1A", false)]
    [InlineData(Icd, "K29.70", false)]
    [InlineData(Icd, "K85.90", false)]
    [InlineData(Icd, "K86.1", false)]
    [InlineData(Icd, "G31.84", false)]
    [InlineData(Icd, "I42.0", false)]
    [InlineData(Icd, "Z87.891", false)]
    [InlineData(Icd, "P04.2", false)]
    [InlineData(Icd9, "357.5", true)]
    [InlineData(Icd9, "425.5", true)]
    [InlineData(Icd9, "535.30", true)]
    [InlineData(Icd9, "571.0", true)]
    [InlineData(Icd9, "571.3", true)]
    [InlineData(Icd9, "965.01", true)]
    [InlineData(Icd9, "969.6", true)]
    [InlineData(Icd9, "969.72", true)]
    [InlineData(Icd9, "980.0", true)]
    [InlineData(Icd9, "760.71", true)]
    [InlineData(Icd9, "760.75", true)]
    [InlineData(Icd9, "779.5", true)]
    [InlineData(Icd9, "571.5", false)]
    [InlineData(Icd9, "535.50", false)]
    [InlineData(Icd9, "980.1", false)]
    [InlineData(Icd9, "965.4", false)]
    [InlineData(Snomed, "231504006", true)]
    [InlineData(Snomed, "5602001", true)]
    [InlineData(Snomed, "66214007", true)]
    [InlineData(Loinc, "81247-9", true)]
    [InlineData(Loinc, "21636-6", true)]
    [InlineData(Loinc, "3397-7", true)]
    [InlineData(Loinc, "5221-7", true)]
    [InlineData(Cpt, "90785", true)]
    [InlineData(Cpt, "90791", true)]
    [InlineData(Cpt, "90837", true)]
    [InlineData(Cpt, "90899", true)]
    [InlineData(Cpt, "81105", true)]
    [InlineData(Cpt, "81162", true)]
    [InlineData(Cpt, "81479", true)]
    [InlineData(Cpt, "59000", true)]
    [InlineData(Cpt, "59400", true)]
    [InlineData(Cpt, "59899", true)]
    [InlineData(Cpt, "90784", false)]
    [InlineData(Cpt, "90900", false)]
    [InlineData(Cpt, "81104", false)]
    [InlineData(Cpt, "81480", false)]
    [InlineData(Cpt, "58999", false)]
    [InlineData(Cpt, "60000", false)]
    [InlineData(Cpt, "99213", false)]
    [InlineData(Cpt, "5940", false)]
    [InlineData(Cpt, "96040", true)]
    [InlineData(Cpt, "96041", true)]
    [InlineData(Cpt, "96105", true)]
    [InlineData(Cpt, "96127", true)]
    [InlineData(Cpt, "96130", true)]
    [InlineData(Cpt, "96146", true)]
    [InlineData(Cpt, "96156", true)]
    [InlineData(Cpt, "96171", true)]
    [InlineData(Cpt, "99408", true)]
    [InlineData(Cpt, "99409", true)]
    [InlineData(Cpt, "99484", true)]
    [InlineData(Cpt, "99492", true)]
    [InlineData(Cpt, "99494", true)]
    [InlineData(Cpt, "80305", true)]
    [InlineData(Cpt, "80377", true)]
    [InlineData(Cpt, "0001U", true)]
    [InlineData(Cpt, "J0571", true)]
    [InlineData(Cpt, "96104", false)]
    [InlineData(Cpt, "96147", false)]
    [InlineData(Cpt, "96155", false)]
    [InlineData(Cpt, "96172", false)]
    [InlineData(Cpt, "99407", false)]
    [InlineData(Cpt, "99410", false)]
    [InlineData(Cpt, "99491", false)]
    [InlineData(Cpt, "99495", false)]
    [InlineData(Cpt, "80304", false)]
    [InlineData(Cpt, "80378", false)]
    [InlineData(Cpt, "0001F", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "H0001", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "H0004", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "H0020", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "H2041", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "T1006", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "T1012", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J0571", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J0575", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J1050", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J1230", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J2315", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J7294", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J7298", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J7307", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "Q9991", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G0396", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G0432", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G0445", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G0475", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G0483", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G0659", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G2067", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G2088", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "S0190", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "S0199", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "S0265", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "S4011", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "S4042", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "S4993", true)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "H2042", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "T1005", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "T1013", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J0570", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J0576", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J7293", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "J7308", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G0398", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G0446", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "G2089", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "S4043", false)]
    [InlineData("http://www.cms.gov/Medicare/Coding/HCPCSReleaseCodeSets", "E0601", false)]
    [InlineData("urn:oid:2.16.840.1.113883.6.285", "H0020", true)]
    [InlineData(Cpt, "86592", true)]
    [InlineData(Cpt, "86631", true)]
    [InlineData(Cpt, "86689", true)]
    [InlineData(Cpt, "86694", true)]
    [InlineData(Cpt, "86701", true)]
    [InlineData(Cpt, "86703", true)]
    [InlineData(Cpt, "86780", true)]
    [InlineData(Cpt, "87110", true)]
    [InlineData(Cpt, "87164", true)]
    [InlineData(Cpt, "87270", true)]
    [InlineData(Cpt, "87285", true)]
    [InlineData(Cpt, "87320", true)]
    [InlineData(Cpt, "87389", true)]
    [InlineData(Cpt, "87391", true)]
    [InlineData(Cpt, "87490", true)]
    [InlineData(Cpt, "87491", true)]
    [InlineData(Cpt, "87494", true)]
    [InlineData(Cpt, "87528", true)]
    [InlineData(Cpt, "87536", true)]
    [InlineData(Cpt, "87563", true)]
    [InlineData(Cpt, "87591", true)]
    [InlineData(Cpt, "87623", true)]
    [InlineData(Cpt, "87626", true)]
    [InlineData(Cpt, "87660", true)]
    [InlineData(Cpt, "87800", true)]
    [InlineData(Cpt, "87806", true)]
    [InlineData(Cpt, "87808", true)]
    [InlineData(Cpt, "87810", true)]
    [InlineData(Cpt, "87850", true)]
    [InlineData(Cpt, "87901", true)]
    [InlineData(Cpt, "87906", true)]
    [InlineData(Cpt, "86591", false)]
    [InlineData(Cpt, "86700", false)]
    [InlineData(Cpt, "86704", false)]
    [InlineData(Cpt, "87388", false)]
    [InlineData(Cpt, "87392", false)]
    [InlineData(Cpt, "87533", false)]
    [InlineData(Cpt, "87540", false)]
    [InlineData(Cpt, "87902", false)]
    [InlineData(Cpt, "87905", false)]
    [InlineData(Cpt, "11976", true)]
    [InlineData(Cpt, "11981", true)]
    [InlineData(Cpt, "11983", true)]
    [InlineData(Cpt, "55250", true)]
    [InlineData(Cpt, "55400", true)]
    [InlineData(Cpt, "55450", true)]
    [InlineData(Cpt, "57170", true)]
    [InlineData(Cpt, "58300", true)]
    [InlineData(Cpt, "58301", true)]
    [InlineData(Cpt, "58321", true)]
    [InlineData(Cpt, "58323", true)]
    [InlineData(Cpt, "58565", true)]
    [InlineData(Cpt, "58600", true)]
    [InlineData(Cpt, "58615", true)]
    [InlineData(Cpt, "58670", true)]
    [InlineData(Cpt, "58671", true)]
    [InlineData(Cpt, "58750", true)]
    [InlineData(Cpt, "58970", true)]
    [InlineData(Cpt, "58976", true)]
    [InlineData(Cpt, "76801", true)]
    [InlineData(Cpt, "76828", true)]
    [InlineData(Cpt, "81025", true)]
    [InlineData(Cpt, "81507", true)]
    [InlineData(Cpt, "81512", true)]
    [InlineData(Cpt, "84702", true)]
    [InlineData(Cpt, "84704", true)]
    [InlineData(Cpt, "89250", true)]
    [InlineData(Cpt, "89398", true)]
    [InlineData(Cpt, "11975", false)]
    [InlineData(Cpt, "11984", false)]
    [InlineData(Cpt, "55200", false)]
    [InlineData(Cpt, "58302", false)]
    [InlineData(Cpt, "58672", false)]
    [InlineData(Cpt, "76800", false)]
    [InlineData(Cpt, "76830", false)]
    [InlineData(Cpt, "81506", false)]
    [InlineData(Cpt, "81513", false)]
    [InlineData(Cpt, "84701", false)]
    [InlineData(Cpt, "84705", false)]
    [InlineData(Cpt, "89240", false)]
    [InlineData("urn:oid:2.16.840.1.113883.6.12", "90791", true)]
    [InlineData(RxNorm, "1010600", true)]
    [InlineData(RxNorm, "351267", true)]
    [InlineData(RxNorm, "864706", true)]
    [InlineData(RxNorm, "7243", true)]
    [InlineData(RxNorm, "3554", true)]
    [InlineData(RxNorm, "82819", true)]
    [InlineData(RxNorm, "29046", false)]
    [InlineData("urn:oid:2.16.840.1.113883.6.88", "351267", true)]
    [InlineData(Snomed, "85005007", true)]
    [InlineData(Snomed, "31956009", true)]
    [InlineData(Snomed, "41040004", true)]
    [InlineData(Snomed, "58756001", true)]
    [InlineData(Snomed, "21647008", true)]
    [InlineData(Snomed, "84758004", true)]
    [InlineData(Snomed, "37344009", true)]
    [InlineData(Snomed, "78267003", true)]
    [InlineData(Snomed, "15167005", true)]
    [InlineData(Snomed, "89765005", true)]
    [InlineData(Snomed, "26416006", true)]
    [InlineData(Snomed, "38247002", true)]
    [InlineData(Snomed, "5002000", true)]
    [InlineData(Snomed, "58727001", true)]
    [InlineData(Snomed, "36923009", true)]
    [InlineData(Snomed, "17226007", true)]
    [InlineData(Snomed, "35919005", true)]
    [InlineData(Snomed, "190905008", true)]
    [InlineData(Snomed, "417357006", true)]
    [InlineData(Snomed, "76670001", true)]
    [InlineData(Snomed, "38804009", true)]
    [InlineData(Snomed, "405769009", true)]
    [InlineData(Snomed, "613003", true)]
    [InlineData(Snomed, "28293008", true)]
    [InlineData(Snomed, "19346006", true)]
    [InlineData(Snomed, "5262007", true)]
    [InlineData(Icd, "G10", true)]
    [InlineData(Icd, "G11.1", true)]
    [InlineData(Icd, "G12.21", true)]
    [InlineData(Icd, "G71.01", true)]
    [InlineData(Icd, "E84.0", true)]
    [InlineData(Icd, "D56.1", true)]
    [InlineData(Icd, "D57.00", true)]
    [InlineData(Icd, "D66", true)]
    [InlineData(Icd, "D67", true)]
    [InlineData(Icd, "E70.0", true)]
    [InlineData(Icd, "E71.0", true)]
    [InlineData(Icd, "E72.11", true)]
    [InlineData(Icd, "E74.02", true)]
    [InlineData(Icd, "E75.02", true)]
    [InlineData(Icd, "E76.01", true)]
    [InlineData(Icd, "Q85.01", true)]
    [InlineData(Icd, "Q87.40", true)]
    [InlineData(Icd9, "333.4", true)]
    [InlineData(Icd9, "334.0", true)]
    [InlineData(Icd9, "335.0", true)]
    [InlineData(Icd9, "359.1", true)]
    [InlineData(Icd9, "277.00", true)]
    [InlineData(Icd9, "282.4", true)]
    [InlineData(Icd9, "282.60", true)]
    [InlineData(Icd9, "286.0", true)]
    [InlineData(Icd9, "286.1", true)]
    [InlineData(Icd9, "270.1", true)]
    [InlineData(Icd9, "759.5", true)]
    [InlineData(Icd9, "759.82", true)]
    [InlineData(Icd9, "759.83", true)]
    [InlineData(Icd9, "237.71", true)]
    [InlineData(Loinc, "21654-9", true)]
    [InlineData(Loinc, "21658-0", true)]
    [InlineData(Loinc, "21667-1", true)]
    [InlineData(Loinc, "21695-2", true)]
    [InlineData(Loinc, "55233-1", true)]
    [InlineData(Loinc, "51969-4", true)]
    [InlineData(Icd, "G43.909", false)]
    [InlineData(Icd, "E73.9", false)]
    [InlineData(Icd, "D50.9", false)]
    [InlineData(Icd9, "359.21", true)]
    [InlineData(Icd9, "330.1", true)]
    [InlineData(Icd9, "271.2", true)]
    [InlineData(Icd9, "277.85", true)]
    [InlineData(Icd9, "277.86", true)]
    [InlineData(Icd9, "271.3", false)]
    [InlineData(Icd9, "346.90", false)]
    [InlineData(Icd, "G71.11", true)]
    [InlineData(Icd, "Q87.11", true)]
    [InlineData(Icd, "D68.00", true)]
    [InlineData(Icd, "D68.1", true)]
    [InlineData(Icd, "D68.2", true)]
    [InlineData(Icd, "D68.51", true)]
    [InlineData(Icd, "E78.011", true)]
    [InlineData(Icd, "E83.110", true)]
    [InlineData(Icd, "E85.1", true)]
    [InlineData(Icd9, "272.0", true)]
    [InlineData(Icd9, "275.01", true)]
    [InlineData(Icd9, "277.39", true)]
    [InlineData(Icd9, "286.2", true)]
    [InlineData(Icd9, "286.3", true)]
    [InlineData(Icd9, "286.4", true)]
    [InlineData(Icd9, "289.81", true)]
    [InlineData(Icd, "E78.00", false)]
    [InlineData(Icd, "D68.4", false)]
    [InlineData(Icd, "D55.0", true)]
    [InlineData(Icd, "D58.0", true)]
    [InlineData(Icd, "E80.20", true)]
    [InlineData(Icd, "E83.01", true)]
    [InlineData(Icd, "E88.01", true)]
    [InlineData(Icd, "Q61.19", true)]
    [InlineData(Icd, "Q61.2", true)]
    [InlineData(Icd, "Q61.3", true)]
    [InlineData(Icd, "Q77.4", true)]
    [InlineData(Icd, "Q78.0", true)]
    [InlineData(Icd, "Q79.60", true)]
    [InlineData(Icd9, "282.0", true)]
    [InlineData(Icd9, "282.1", true)]
    [InlineData(Icd9, "282.2", true)]
    [InlineData(Icd9, "282.3", true)]
    [InlineData(Icd9, "273.4", true)]
    [InlineData(Icd9, "275.1", true)]
    [InlineData(Icd9, "277.1", true)]
    [InlineData(Icd9, "277.4", true)]
    [InlineData(Icd9, "753.12", true)]
    [InlineData(Icd9, "753.13", true)]
    [InlineData(Icd9, "753.14", true)]
    [InlineData(Icd9, "756.4", true)]
    [InlineData(Icd9, "756.51", true)]
    [InlineData(Icd9, "756.83", true)]
    [InlineData(Icd, "Q61.00", false)]
    [InlineData(Icd9, "753.10", false)]
    [InlineData(Icd, "A74.9", true)]
    [InlineData(Icd, "D61.09", true)]
    [InlineData(Icd, "D81.9", true)]
    [InlineData(Icd, "E25.0", true)]
    [InlineData(Icd, "E88.40", true)]
    [InlineData(Icd, "G60.0", true)]
    [InlineData(Icd, "H35.50", true)]
    [InlineData(Icd, "N07.9", true)]
    [InlineData(Icd9, "079.88", true)]
    [InlineData(Icd9, "079.98", true)]
    [InlineData(Icd9, "077.0", true)]
    [InlineData(Icd9, "077.98", true)]
    [InlineData(Icd9, "077.99", false)]
    [InlineData(Icd9, "255.2", true)]
    [InlineData(Icd9, "279.2", true)]
    [InlineData(Icd9, "277.87", true)]
    [InlineData(Icd9, "284.09", true)]
    [InlineData(Icd9, "356.1", true)]
    [InlineData(Icd9, "362.74", true)]
    [InlineData(Icd, "D61.9", false)]
    [InlineData(Icd, "H35.30", false)]
    [InlineData(Icd9, "079.99", false)]
    [InlineData(Icd9, "284.81", false)]
    public void Codes_are_classified(string system, string code, bool expected) =>
        Assert.Equal(
            expected,
            Sensitive("Condition", $$$"""{"code":{"coding":[{{{Coded(system, code)}}}]}}""")
        );

    /// <summary>Content that only a later coding, a category, a label or the wording gives away.</summary>
    /// <param name="type">FHIR resource type.</param>
    /// <param name="json">The resource.</param>
    /// <param name="expected">Whether it is sensitive.</param>
    [Theory]
    [InlineData("Condition", """{"code":{"coding":[{"system":"http://snomed.info/sct","code":"38341003"},{"system":"http://hl7.org/fhir/sid/icd-10-cm","code":"F41.1"}]}}""", true)]
    [InlineData("Condition", """{"category":[{"text":"Behavioral health"}],"code":{"text":"Synthetic entry"}}""", true)]
    [InlineData("Observation", """{"code":{"text":"Panel"},"component":[{"code":{"text":"HIV 1 antibody"}}]}""", true)]
    [InlineData("DocumentReference", """{"type":{"coding":[{"display":"Psychotherapy note"}]}}""", true)]
    [InlineData("Observation", """{"meta":{"security":[{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R"}]}}""", true)]
    [InlineData("Observation", """{"meta":{"security":[{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"N"}]}}""", false)]
    [InlineData("Observation", """{"code":{"text":"Urine drug screen"}}""", true)]
    [InlineData("AllergyIntolerance", """{"code":{"text":"Fentanyl"}}""", false)]
    [InlineData("MedicationRequest", """{"medicationReference":{"display":"sertraline 50 MG tablet"}}""", true)]
    [InlineData("Observation", """{"code":{"text":"Archive shiver marker"}}""", false)]
    [InlineData("Observation", """{"meta":{"security":[{"system":"http://terminology.hl7.org/CodeSystem/v3-ActCode","code":"SPI"}]}}""", true)]
    [InlineData("ServiceRequest", """{"code":{"text":"Panel"},"orderDetail":[{"text":"HIV antibody"}]}""", true)]
    [InlineData("Condition", """{"code":{"coding":[{"system":"http://snomed.info/sct","code":"38341003"},{"system":"http://hl7.org/fhir/sid/icd-10-cm","code":"I10"},{"system":"http://hl7.org/fhir/sid/icd-10-cm","code":"F11.20"}]}}""", true)]
    [InlineData("DiagnosticReport", """{"code":{"text":"Panel"},"conclusionCode":[{"coding":[{"system":"http://hl7.org/fhir/sid/icd-10-cm","code":"Z15.01"}]}]}""", true)]
    [InlineData("MedicationRequest", """{"contained":[{"resourceType":"Medication","id":"m1","code":{"text":"sertraline 50 MG tablet"}}],"medicationReference":{"reference":"#m1"}}""", true)]
    [InlineData("MedicationRequest", """{"contained":[{"resourceType":"Medication","id":"m1","code":{"text":"lisinopril 10 MG tablet"}}],"medicationReference":{"reference":"#m1"}}""", false)]
    [InlineData("MedicationRequest", """{"contained":[{"resourceType":"Medication","id":"m1","ingredient":[{"itemCodeableConcept":{"text":"sertraline"}}]}],"medicationReference":{"reference":"#m1"}}""", true)]
    [InlineData("MedicationRequest", """{"contained":[{"resourceType":"Medication","id":"m1","ingredient":[{"itemReference":{"reference":"#s1","display":"sertraline"}}]}],"medicationReference":{"reference":"#m1"}}""", true)]
    [InlineData("MedicationRequest", """{"contained":[{"resourceType":"Medication","id":"m1","ingredient":[{"itemCodeableConcept":{"text":"lisinopril"}}]}],"medicationReference":{"reference":"#m1"}}""", false)]
    [InlineData("List", """{"entry":[{"item":{"reference":"MedicationStatement/m1","display":"sertraline 50 MG tablet"}}]}""", true)]
    [InlineData("List", """{"entry":[{"item":{"display":"HIV antibody"}}]}""", true)]
    [InlineData("List", """{"entry":[{"item":{"reference":"MedicationStatement/m1","display":"lisinopril"}}]}""", false)]
    [InlineData("List", """{"entry":[{"item":{"reference":"AllergyIntolerance/a1","display":"Fentanyl"}}]}""", false)]
    [InlineData("List", """{"code":{"coding":[{"system":"http://loinc.org","code":"48765-2"}]},"entry":[{"item":{"display":"Fentanyl"}}]}""", false)]
    [InlineData("Condition", """{"code":{"text":"Synthetic entry"},"evidence":[{"code":[{"coding":[{"system":"http://snomed.info/sct","code":"38341003"},{"system":"http://hl7.org/fhir/sid/icd-10-cm","code":"F32.9"}]}]}]}""", true)]
    [InlineData("Condition", """{"code":{"text":"Synthetic entry"},"evidence":[{"detail":[{"display":"HIV antibody"}]}]}""", true)]
    [InlineData("Condition", """{"code":{"text":"Synthetic entry"},"evidence":[{"code":[{"coding":[{"system":"http://hl7.org/fhir/sid/icd-10-cm","code":"I10"}]}]}]}""", false)]
    [InlineData("MedicationRequest", """{"medicationCodeableConcept":{"coding":[{"system":"http://www.nlm.nih.gov/research/umls/rxnorm","code":"29046"}]}}""", true)]
    [InlineData("MedicationStatement", """{"medicationCodeableConcept":{"coding":[{"system":"http://hl7.org/fhir/sid/ndc","code":"00000-0000-00"}]}}""", true)]
    [InlineData("Medication", """{"code":{"coding":[{"system":"http://www.nlm.nih.gov/research/umls/rxnorm","code":"29046"}]}}""", true)]
    [InlineData("MedicationRequest", """{"medicationReference":{"reference":"#m"},"contained":[{"resourceType":"Medication","id":"m","code":{"coding":[{"system":"http://www.nlm.nih.gov/research/umls/rxnorm","code":"29046"}]}}]}""", true)]
    [InlineData("MedicationRequest", """{"contained":[{"resourceType":"Medication","ingredient":[{"itemCodeableConcept":{"coding":[{"system":"http://www.nlm.nih.gov/research/umls/rxnorm","code":"29046"}]}}]}]}""", true)]
    [InlineData("MedicationRequest", """{"medicationCodeableConcept":{"coding":[{"system":"http://www.nlm.nih.gov/research/umls/rxnorm","code":"29046","display":"lisinopril"}]}}""", false)]
    [InlineData("MedicationRequest", """{"medicationCodeableConcept":{"text":"lisinopril","coding":[{"system":"http://www.nlm.nih.gov/research/umls/rxnorm","code":"29046"}]}}""", false)]
    [InlineData("MedicationRequest", """{"medicationReference":{"display":"lisinopril"},"contained":[{"resourceType":"Medication","code":{"coding":[{"system":"http://www.nlm.nih.gov/research/umls/rxnorm","code":"29046"}]}}]}""", false)]
    public void Resources_are_classified(string type, string json, bool expected) =>
        Assert.Equal(expected, Sensitive(type, json));

    /// <summary>Common names for tests, conditions and procedures in the sensitive categories are recognised.</summary>
    /// <param name="text">The name as written on a record.</param>
    [Theory]
    [InlineData("Trisomy 21")]
    [InlineData("Down syndrome")]
    [InlineData("Down's syndrome")]
    [InlineData("Huntington's chorea")]
    [InlineData("Huntington disease")]
    [InlineData("Cystic fibrosis")]
    [InlineData("Sickle cell trait")]
    [InlineData("Klinefelter syndrome")]
    [InlineData("Turner syndrome")]
    [InlineData("Fragile X syndrome")]
    [InlineData("Duchenne muscular dystrophy")]
    [InlineData("Hemophilia A")]
    [InlineData("Beta thalassemia")]
    [InlineData("Hereditary ataxia")]
    [InlineData("CFTR gene mutation analysis")]
    [InlineData("Myotonic dystrophy")]
    [InlineData("Spinal muscular atrophy")]
    [InlineData("Marfan syndrome")]
    [InlineData("Phenylketonuria")]
    [InlineData("Neurofibromatosis type 1")]
    [InlineData("Prader-Willi syndrome")]
    [InlineData("Tay-Sachs disease")]
    [InlineData("von Willebrand disease")]
    [InlineData("Factor V Leiden mutation")]
    [InlineData("Hemochromatosis")]
    [InlineData("Familial hypercholesterolemia")]
    [InlineData("Down’s syndrome")]
    [InlineData("Huntington’s disease")]
    [InlineData("Turner’s syndrome")]
    [InlineData("Acute intermittent porphyria")]
    [InlineData("Wilson's disease")]
    [InlineData("Alpha-1 antitrypsin deficiency")]
    [InlineData("Polycystic kidney disease")]
    [InlineData("Osteogenesis imperfecta")]
    [InlineData("Achondroplasia")]
    [InlineData("Ehlers-Danlos syndrome")]
    [InlineData("Hereditary spherocytosis")]
    [InlineData("G6PD deficiency")]
    [InlineData("HIV1 RNA")]
    [InlineData("HIV1/2 Ab")]
    [InlineData("HPV")]
    [InlineData("Human papillomavirus")]
    [InlineData("RPR")]
    [InlineData("VDRL")]
    [InlineData("Borderline personality disorder")]
    [InlineData("Mood disorder")]
    [InlineData("Dysthymia")]
    [InlineData("Adjustment disorder")]
    [InlineData("Acute stress disorder")]
    [InlineData("Gender dysphoria")]
    [InlineData("Opioid-use disorder")]
    [InlineData("Alcohol-use disorder")]
    [InlineData("Amphetamine use disorder")]
    [InlineData("IVF")]
    [InlineData("Vasectomy")]
    [InlineData("Tubal ligation")]
    [InlineData("PHQ-9")]
    [InlineData("GAD-7")]
    public void Common_names_are_classified(string text) =>
        Assert.True(SensitivityRules.IsSensitiveCoding(null, null, text));

    /// <summary>HIV, contraceptive and methadone medicines are recognised by name.</summary>
    /// <param name="name">The medicine as written on a record.</param>
    [Theory]
    [InlineData("Truvada 200 MG-300 MG tablet")]
    [InlineData("bictegravir / emtricitabine / tenofovir alafenamide")]
    [InlineData("ethinyl estradiol / levonorgestrel")]
    [InlineData("Nexplanon 68 MG implant")]
    [InlineData("methadone 10 MG tablet")]
    public void Medicines_are_classified(string name) =>
        Assert.True(FhirFields.LooksSensitiveMedication("MedicationRequest", name));
}

/// <summary>Database checks: file entries, re-flagging, explicit marks and the current list.</summary>
public class SensitivityStorageTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private HealthTools Tools => fx.Get<HealthTools>();
    private HealthImporter Importer => fx.Get<HealthImporter>();

    private async Task<Provider> NewProvider(string sensitivity = Sensitivity.Standard)
    {
        await using var db = fx.Health();
        var provider = new Provider
        {
            Name = "Provider-" + Guid.NewGuid().ToString("N")[..8],
            DefaultSensitivity = sensitivity,
        };
        db.Providers.Add(provider);
        await db.SaveChangesAsync();
        return provider;
    }

    private Task<ImportResult> Import(Guid subject, Provider provider, params string[] resources)
    {
        var name = $"sensitivity-{Guid.NewGuid():N}.json";
        var entries = string.Join(',', resources.Select(r => $$$"""{"resource":{{{r}}}}"""));
        File.WriteAllText(
            Path.Combine(fx.DocumentRoot, "Pending", name),
            $$$"""{"resourceType":"Bundle","type":"collection","entry":[{{{entries}}}]}"""
        );
        return Importer.ImportAsync(subject, provider, "standard", name, null);
    }

    private static string Condition(string id, string icd) =>
        $$$"""{"resourceType":"Condition","id":"{{{id}}}","code":{"coding":[{"system":"http://snomed.info/sct","code":"38341003"},{"system":"http://hl7.org/fhir/sid/icd-10-cm","code":"{{{icd}}}"}]}}""";

    /// <summary>One sensitive entry, in a later coding, raises the file's own document entry.</summary>
    [DbFact]
    public async Task A_sensitive_entry_raises_the_file_document_and_reflag_raises_old_rows()
    {
        var owner = fx.NewPerson();
        var friend = fx.NewPerson();
        var provider = await NewProvider();
        await Import(owner.Id, provider, Condition("c-1", "G12.9"));
        var access = fx.Get<AccessService>();
        using (DbFixture.As(owner.Login))
            await access.CreateGrantAsync(await access.GetCallerAsync(), owner.Id, friend.Id, includeSensitive: false, null, null);

        await using (var db = fx.Health())
        {
            var rows = await db
                .Resources.Where(r => r.SubjectId == owner.Id && r.ResourceType != "Provenance")
                .ToListAsync();
            Assert.Equal(2, rows.Count);
            Assert.All(rows, r => Assert.Equal(Sensitivity.Sensitive, r.Sensitivity));
            // As stored before these rules existed.
            foreach (var row in rows)
                row.Sensitivity = Sensitivity.Standard;
            await db.SaveChangesAsync();
        }

        var preview = await Importer.ReflagSensitiveAsync(preview: true);
        Assert.True(preview >= 2);
        await using (var unchanged = fx.Health())
        {
            Assert.All(
                await unchanged.Resources.Where(r => r.SubjectId == owner.Id && r.ResourceType != "Provenance").ToListAsync(),
                r => Assert.Equal(Sensitivity.Standard, r.Sensitivity)
            );
        }
        using (DbFixture.As(friend.Login))
            Assert.Contains(provider.Name, await Tools.SearchHealthRecords(owner.Name, "Condition"));

        Assert.Equal(preview, await Importer.ReflagSensitiveAsync());
        using (DbFixture.As(friend.Login))
            Assert.DoesNotContain(provider.Name, await Tools.SearchHealthRecords(owner.Name, "Condition"));
        using (DbFixture.As(owner.Login))
            Assert.Contains(provider.Name, await Tools.SearchHealthRecords("me", "Condition"));

        await using var check = fx.Health();
        Assert.All(
            await check
                .Resources.Where(r => r.SubjectId == owner.Id && r.ResourceType != "Provenance")
                .ToListAsync(),
            r => Assert.Equal(Sensitivity.Sensitive, r.Sensitivity)
        );
        Assert.Equal(0, await Importer.ReflagSensitiveAsync());
    }

    private async Task<ImportResult> ImportFile(
        Guid subject,
        Provider provider,
        string name,
        string content,
        string sensitivity = Sensitivity.Standard
    )
    {
        File.WriteAllText(Path.Combine(fx.DocumentRoot, "Pending", name), content);
        return await Importer.ImportAsync(subject, provider, sensitivity, name, null);
    }

    /// <summary>Importing a file again as sensitive raises what the first import stored.</summary>
    [DbFact]
    public async Task Reimporting_a_file_as_sensitive_raises_what_is_already_stored()
    {
        var owner = fx.NewPerson();
        var provider = await NewProvider();
        var content =
            $$$$"""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Condition","id":"plain-{{{{Guid.NewGuid():N}}}}","code":{"text":"Synthetic condition"}}}]}""";
        var name = $"mark-{Guid.NewGuid():N}.json";
        await ImportFile(owner.Id, provider, name, content);
        await ImportFile(owner.Id, provider, name, content, Sensitivity.Sensitive);
        await ImportFile(owner.Id, provider, name, content);

        await using var db = fx.Health();
        var rows = await db.Resources.Where(r => r.SubjectId == owner.Id).ToListAsync();
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(Sensitivity.Sensitive, r.Sensitivity));
        Assert.Contains(
            "securityLabel",
            Assert.Single(rows, r => r.ResourceType == "DocumentReference").Resource
        );
    }

    /// <summary>A restricted C-CDA document covers every entry read from it.</summary>
    [DbFact]
    public async Task A_restricted_clinical_document_raises_every_entry()
    {
        var owner = fx.NewPerson();
        var provider = await NewProvider();
        var id = Guid.NewGuid().ToString("N");
        var content = $"""
            <ClinicalDocument xmlns="urn:hl7-org:v3">
              <id root="{id}" />
              <confidentialityCode code="R" />
              <component><structuredBody><component><section>
                <code code="11450-4" codeSystem="2.16.840.1.113883.6.1" />
                <entry><act classCode="ACT" moodCode="EVN"><entryRelationship typeCode="SUBJ">
                  <observation classCode="OBS" moodCode="EVN">
                    <id root="{id}" extension="p1" />
                    <value xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="CD" code="38341003" codeSystem="2.16.840.1.113883.6.96" displayName="Synthetic condition" />
                  </observation>
                </entryRelationship></act></entry>
              </section></component></structuredBody></component>
            </ClinicalDocument>
            """;
        await ImportFile(owner.Id, provider, $"restricted-{id}.xml", content);

        await using var db = fx.Health();
        var rows = await db.Resources.Where(r => r.SubjectId == owner.Id).ToListAsync();
        Assert.Contains(rows, r => r.ResourceType == "Condition");
        Assert.All(rows, r => Assert.Equal(Sensitivity.Sensitive, r.Sensitivity));
    }

    /// <summary>Marking a corrected record also raises the version it replaced.</summary>
    [DbFact]
    public async Task A_sensitive_correction_raises_earlier_versions()
    {
        var me = fx.NewPerson();
        static string Fact(string text) =>
            $$$"""{"resourceType":"Condition","clinicalStatus":{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/condition-clinical","code":"active"}]},"code":{"text":"{{{text}}}"}}""";
        using (DbFixture.As(me.Login))
        {
            await Tools.AddSelfReportedHealthFact(Fact("Synthetic first wording"));
            Guid id;
            await using (var first = fx.Health())
                id = (await first.Resources.SingleAsync(r => r.SubjectId == me.Id)).Id;
            await Tools.CorrectSelfReportedHealthFact(
                id.ToString(),
                Fact("Synthetic second wording"),
                sensitive: true
            );
        }

        await using var db = fx.Health();
        var rows = await db.Resources.Where(r => r.SubjectId == me.Id).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(Sensitivity.Sensitive, r.Sensitivity));
    }

    /// <summary>A person can mark a self-report and lab rows the rules do not recognise, including ones already saved.</summary>
    [DbFact]
    public async Task A_person_can_mark_self_reports_and_lab_results_sensitive()
    {
        var me = fx.NewPerson();
        var provider = await NewProvider();
        const string fact =
            """{"resourceType":"Condition","clinicalStatus":{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/condition-clinical","code":"active"}]},"code":{"text":"Synthetic condition"}}""";
        const string rows =
            """[{"test":"Synthetic Marker","value":"1","collectedOn":"2020-02-03"}]""";
        using (DbFixture.As(me.Login))
        {
            await Tools.AddSelfReportedHealthFact(fact);
            await Tools.AddSelfReportedHealthFact(fact, sensitive: true);
            await Tools.ImportLabResults(rows, provider.Name, confirm: true);
            await Tools.ImportLabResults(rows, provider.Name, confirm: true, sensitive: true);
        }

        await using var db = fx.Health();
        var stored = await db
            .Resources.Where(r =>
                r.SubjectId == me.Id
                && (r.ResourceType == "Condition" || r.ResourceType == "Observation")
            )
            .ToListAsync();
        Assert.Equal(2, stored.Count);
        Assert.All(stored, r => Assert.Equal(Sensitivity.Sensitive, r.Sensitivity));
    }

    /// <summary>The self-reported list's date never comes from a row the reader may not see.</summary>
    [DbFact]
    public async Task Current_list_dates_self_reports_from_visible_rows_only()
    {
        var owner = fx.NewPerson();
        var friend = fx.NewPerson();
        static string Fact(string text) =>
            $$$"""{"resourceType":"Condition","clinicalStatus":{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/condition-clinical","code":"active"}]},"code":{"text":"{{{text}}}"}}""";
        var access = fx.Get<AccessService>();
        using (DbFixture.As(owner.Login))
        {
            await Tools.AddSelfReportedHealthFact(Fact("Synthetic visible condition"));
            await Tools.AddSelfReportedHealthFact(
                Fact("Synthetic hidden condition"),
                sensitive: true
            );
            await access.CreateGrantAsync(
                await access.GetCallerAsync(),
                owner.Id,
                friend.Id,
                includeSensitive: false,
                null,
                null
            );
        }

        DateTimeOffset visible;
        await using (var db = fx.Health())
        {
            var rows = await db.Resources.Where(r => r.SubjectId == owner.Id).ToListAsync();
            var shown = Assert.Single(rows, r => r.Sensitivity == Sensitivity.Standard);
            var hidden = Assert.Single(rows, r => r.Sensitivity == Sensitivity.Sensitive);
            shown.AssertedAt = new DateTimeOffset(2020, 1, 2, 0, 0, 0, TimeSpan.Zero);
            hidden.AssertedAt = new DateTimeOffset(2021, 3, 4, 0, 0, 0, TimeSpan.Zero);
            visible = shown.AssertedAt;
            await db.SaveChangesAsync();
        }

        using (DbFixture.As(friend.Login))
        {
            var result = await Tools.GetCurrentHealthList("problems", owner.Name);
            using var parsed = JsonDocument.Parse(result);
            var list = Assert.Single(parsed.RootElement.GetProperty("sources").EnumerateArray());
            Assert.Equal(visible, list.GetProperty("assertedAt").GetDateTimeOffset());
            Assert.DoesNotContain("2021-03-04", result);
        }
    }

    /// <summary>A standard share learns neither a sensitive provider's name nor its visit date from the current list.</summary>
    /// <param name="markedAfterImport">Whether the provider was marked sensitive only after its records arrived.</param>
    [DbTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Current_list_leaves_out_sensitive_providers_for_a_standard_share(
        bool markedAfterImport
    )
    {
        var owner = fx.NewPerson();
        var friend = fx.NewPerson();
        var provider = await NewProvider(
            markedAfterImport ? Sensitivity.Standard : Sensitivity.Sensitive
        );
        // Unique per case: the same file cannot be imported for two people.
        var id = "m-" + Guid.NewGuid().ToString("N")[..8];
        await Import(
            owner.Id,
            provider,
            $$$"""{"resourceType":"MedicationStatement","id":"{{{id}}}","status":"active","medicationCodeableConcept":{"text":"Synthetic medicine"}}""",
            $$$"""{"resourceType":"List","id":"l-1","status":"current","mode":"snapshot","date":"2021-07-08","code":{"coding":[{"system":"http://loinc.org","code":"10160-0"}]},"entry":[{"item":{"reference":"MedicationStatement/{{{id}}}"}}]}"""
        );
        if (markedAfterImport)
        {
            await using var db = fx.Health();
            await db
                .Providers.Where(p => p.Id == provider.Id)
                .ExecuteUpdateAsync(u =>
                    u.SetProperty(p => p.DefaultSensitivity, Sensitivity.Sensitive)
                );
        }
        var access = fx.Get<AccessService>();
        using (DbFixture.As(owner.Login))
        {
            await access.CreateGrantAsync(
                await access.GetCallerAsync(),
                owner.Id,
                friend.Id,
                includeSensitive: false,
                null,
                null
            );
            Assert.Contains(provider.Name, await Tools.GetCurrentHealthList("medications"));
        }

        using (DbFixture.As(friend.Login))
        {
            var shared = await Tools.GetCurrentHealthList("medications", owner.Name);
            Assert.DoesNotContain(provider.Name, shared);
            Assert.DoesNotContain("2021-07-08", shared);
        }
    }
}
