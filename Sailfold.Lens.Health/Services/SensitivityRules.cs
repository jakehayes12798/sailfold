using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sailfold.Lens.Health.Services;

/// <summary>
/// The rules that put a record in the sensitive tier automatically, for the categories ADR-0006 names: mental health,
/// substance use, reproductive and genetic information (with HIV and sexually transmitted infections). A starting
/// point to review, not a clinical classification: a record these miss stays standard until a person marks it. Vaccine
/// codes are not read, so immunizations are flagged only by a security label or an explicit mark.
/// </summary>
public static partial class SensitivityRules
{
    // ICD-10-CM prefixes, compared without the dot.
    private static readonly string[] Icd10Prefixes =
    [
        "F", // mental, behavioural and substance use disorders
        "O", // pregnancy and childbirth
        "Z3", // contraception, procreation, pregnancy and birth
        "Z14", "Z15", // genetic carrier and susceptibility
        "Q9", // chromosomal abnormalities
        "B20", "Z21", // HIV
        "A5", "A60", "A63", "A64", // sexually transmitted infections
        "Z113", "Z114", "Z202", "Z206", "Z717", "Z725", // screening, exposure and counselling for those
        "R75", // inconclusive HIV result
        "Z1371", // genetic carrier screening
        "X7", "X80", "X81", "X82", "X83", // intentional self-harm, external causes
        "N46", "N96", "N97", // infertility and recurrent pregnancy loss
        "R4585", "R4588", "T1491", "Z915", // suicidal ideation, self-harm, attempt and their history
        "R780", "R781", "R782", "R783", "R784", "R785", // alcohol and drugs found in blood
        "Z714", "Z715", // alcohol and drug counselling
        "Z865", "Z81", // history of mental disorders
        "Z8481", // family history of carrying a genetic disease
        "Z975", "Z985", // contraceptive device in place and sterilization status
        "B9735", // HIV 2 as the cause of another disease
        // Conditions caused by alcohol, and alcohol poisoning.
        "E244", "G312", "G621", "G721", "I426", "K292", "K70", "K852", "K860", "Q860", "T510",
        "T40", "T436", // narcotics, hallucinogens and stimulants: poisoning, adverse effect and underdosing
        "P043", "P044", "P961", // newborn affected by maternal alcohol or drug use
        "Z640", "Z641", "Z875", // unwanted pregnancy, multiparity and history of pregnancy complications
        // Inherited conditions, whose diagnosis is itself genetic information.
        "G10", "G11", "G12", "G710", "G711", // ataxias, atrophies, dystrophies and myotonic disorders
        "D55", "D56", "D57", "D58", "D66", "D67", "D680", "D681", "D682", "D685", // blood and clotting disorders
        "E70", "E71", "E72", "E74", "E75", "E76", "E84", // metabolism and cystic fibrosis
        "E7801", "E80", "E8301", "E8311", "E850", "E851", "E852", "E8801", // cholesterol, porphyrin, metal, protein
        "Q85", "Q8711", "Q874", // phakomatoses, Prader-Willi and Marfan syndrome
        "Q611", "Q612", "Q613", // polycystic kidney disease
        "Q774", "Q780", "Q796", // achondroplasia, osteogenesis imperfecta and Ehlers-Danlos syndrome
        "D610", "D81", "E25", // constitutional aplastic anemia, combined immunodeficiency and adrenogenital disorders
        "E884", "G60", "H355", "N07", // mitochondrial, neuropathy, retinal dystrophy and kidney disease
        "A74", // other chlamydial diseases
    ];

    // ICD-9-CM diagnosis prefixes, compared without the dot.
    private static readonly string[] Icd9Prefixes =
    [
        "29", "30", "31", // mental disorders including substance use, 290-319
        "63", "64", "65", "66", "67", // pregnancy and childbirth, 630-679
        "V22", "V23", "V24", "V25", "V26", "V27", "V28", // pregnancy, contraception and procreation
        "V455", "V615", "V616", "V617", "V724", "V91", // contraceptive device, pregnancy problems and tests
        "606", "628", "62981", // infertility and recurrent pregnancy loss
        "042", "07953", "79571", "V08", "V6544", // HIV
        "09", "0541", "07811", "131", "0794", "79505", "79515", "79675", // sexually transmitted infections
        "V016", "V027", "V028", "V692", "V745", // their exposure, carrier state, behaviour and screening
        "758", "V83", "V84", "V189", "V8271", "V8279", // chromosomal anomalies and genetics
        "E95", "V6284", // suicide, self-inflicted injury and suicidal ideation
        "V11", "V170", "V184", // personal and family history of mental disorders
        "V6542", "7903", "7960", // substance use counselling, alcohol and toxicology findings
        "3575", "4255", "5353", "5710", "5711", "5712", "5713", "9800", // alcohol-caused conditions and poisoning
        "9650", "9696", "9697", // narcotic, hallucinogen and stimulant poisoning
        "76071", "76072", "76073", "76075", "7795", // newborn affected by maternal alcohol or drug use
        // Inherited conditions, as in the ICD-10 list.
        "2377", "270", "2710", "2711", "2727", "2770", "2775", "282", "2860", "2861", "3334", "334", "335",
        "3590", "3591", "7595", "7596", "75981", "75982", "75983",
        "2862", "2863", "2864", "28981", // other clotting disorders
        "3592", "330", "2712", "27785", "27786", // myotonic, childhood cerebral, fructose, fatty acid and peroxisomal
        "2734", "2751", "2771", "2774", // alpha-1 antitrypsin, copper, porphyrin and bilirubin metabolism
        "75312", "75313", "75314", "7564", "75651", "75683", // polycystic kidney, bone and connective tissue
        "2552", "2792", "27787", "2840", "356", "3627", // adrenogenital, immune, mitochondrial, anemia, nerve and retina
        "07988", "07998", "0770", "07798", // other and unspecified chlamydial infection
        // Broader than the ICD-10 codes, because ICD-9 does not separate the inherited forms: all pure
        // hypercholesterolemia, iron metabolism and amyloidosis records.
        "2720", "2750", "2773",
    ];

    // FHIR names ICD-9-CM diagnoses and procedures with one system; the OID table has only the diagnosis OID.
    private const string Icd9ProcedureOid = "2.16.840.1.113883.6.104";

    // SNOMED CT concepts. Only the listed codes match (no descendants); the wording rules below cover the rest.
    private static readonly HashSet<string> SnomedCodes =
    [
        "35489007", "370143000", "197480006", "21897009", "371631005", "47505003", "13746004", "58214004",
        "191736004", "406506008", "408856003", "72366004", "56882008", "78004001", "6471006", "82313006",
        "66590003", "7200002", "75544000", "191816009",
        "77386006", "72892002", "17369002", "8619003",
        "86406008", "15628003", "76272004", "105629000",
        "231504006", "5602001", "66214007",
        // Substance use, by substance.
        "85005007", "31956009", "21647008", "84758004", "70340006", "37344009", "78267003", "89765005", "56294008",
        "26416006", "228366006", "37331004", "38247002", "1383008", "7071007", "15167005", "74851005", "39951001",
        "64386003", "5002000", "58727001", "34938008",
        // Mental health.
        "36923009", "66344007", "17226007", "20010003", "35919005",
        // Inherited conditions.
        "41040004", "58756001", "190905008", "417357006", "127040003", "76670001", "73297009", "38804009",
        "405769009", "22053006", "613003", "387732009", "28293008", "90935002", "19346006", "40108008", "65959000",
        "5262007", "77956009", "7573000",
    ];

    // LOINC: pregnancy (hCG), HIV, chlamydia, gonorrhoea, syphilis screening, depression or anxiety scores, genetic
    // reports and urine cocaine.
    private static readonly HashSet<string> LoincCodes =
    [
        "2106-3", "2118-8", "19080-1", "21198-7",
        "56888-1", "75622-1", "20447-9", "31201-7",
        "43304-5", "43305-2", "20507-0",
        "44249-1", "44261-6", "55757-9", "69737-5", "70274-6",
        "81247-9", "21636-6", "3397-7", "5221-7",
        "21654-9", "21658-0", "21667-1", "21695-2", "55233-1", "51969-4",
    ];

    // CPT ranges, by number only (the descriptions are licensed): psychiatry, molecular pathology and genomic
    // sequencing, maternity care and delivery, contraception, sterilisation, fertility, pregnancy testing, obstetric
    // ultrasound, and tests for HIV and sexually transmitted infections.
    private static readonly (int First, int Last)[] CptRanges =
    [
        (90785, 90899), (81105, 81479), (59000, 59899),
        (11976, 11976), (11981, 11983), // implant insertion and removal
        (55250, 55250), (55400, 55450), // vasectomy, its reversal and ligation
        (57170, 57170), (58300, 58301), // diaphragm and intrauterine device
        (58321, 58323), (58970, 58976), (89250, 89398), // insemination, in vitro fertilisation and its laboratory work
        (58565, 58565), (58600, 58615), (58670, 58671), (58750, 58750), // tubal sterilisation and its reversal
        (76801, 76828), // obstetric ultrasound and fetal echocardiography
        (81025, 81025), (84702, 84704), (81507, 81512), // pregnancy tests and prenatal screening
        // HIV tests, viral drug resistance included.
        (86689, 86689), (86701, 86703), (87389, 87391), (87534, 87539), (87806, 87806), (87900, 87901), (87903, 87904),
        (87906, 87906),
        // Syphilis, chlamydia, gonorrhoea and tests for several organisms at once.
        (86592, 86593), (86631, 86632), (86780, 86780), (87110, 87110), (87164, 87166), (87270, 87270), (87285, 87285),
        (87320, 87320), (87490, 87492), (87494, 87494), (87590, 87592), (87800, 87801), (87810, 87810), (87850, 87850),
        // Mental and behavioural health screening, testing and care; substance use screening and drug testing; genetic
        // counselling.
        (96040, 96041), (96105, 96146), (96156, 96171), (99408, 99409), (99484, 99484), (99492, 99494), (80305, 80377),
        // Herpes simplex, human papillomavirus, trichomonas and Mycoplasma genitalium.
        (86694, 86696), (87273, 87274), (87528, 87530), (87563, 87563), (87623, 87626), (87660, 87661), (87808, 87808),
    ];

    // HCPCS Level II ranges, by letter and number: behavioural health and substance use services and medicines,
    // contraception, fertility and abortion, genetic counselling, and tests for HIV, HPV and drugs.
    private static readonly (char Letter, int First, int Last)[] HcpcsRanges =
    [
        ('H', 1, 2041), ('T', 1006, 1012), ('G', 2067, 2088), ('G', 396, 397),
        ('J', 571, 575), ('J', 1230, 1230), ('J', 2315, 2315), ('Q', 9991, 9992),
        ('J', 1050, 1050), ('J', 7294, 7307), ('S', 190, 191), ('S', 199, 199), ('S', 4981, 4981), ('S', 4989, 4989),
        ('S', 4993, 4993), ('S', 4011, 4042), ('S', 265, 265),
        ('G', 432, 435), ('G', 442, 445), ('G', 475, 476), ('G', 480, 483), ('G', 659, 659),
    ];

    private const string HcpcsOid = "2.16.840.1.113883.6.285";

    // A CPT code is five digits, or four digits and U for a proprietary laboratory analysis, most of them genetic.
    private static bool IsSensitiveCpt(string code) =>
        code.Length == 5 && code[4] is 'U' or 'u' && code[..4].All(char.IsAsciiDigit)
        || int.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && CptRanges.Any(r => number >= r.First && number <= r.Last);

    private static bool IsSensitiveHcpcs(string code) =>
        code.Length == 5
        && int.TryParse(code.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && HcpcsRanges.Any(r => r.Letter == char.ToUpperInvariant(code[0]) && number >= r.First && number <= r.Last);

    // RxNorm concepts for medicines that treat substance use disorders, so an order that carries only the code is
    // recognised. Listed from NLM RxNav; concepts added or retired since are not here.
    private static readonly HashSet<string> RxNormCodes =
    [
        // buprenorphine: ingredient, brand, product and pack concepts
        "1819", "203840", "203841", "205533", "238129", "246474", "250426", "351264", "351265", "351266",
        "351267", "352364", "352990", "904870", "904871", "904874", "904876", "904878", "904880", "904882",
        "1010600", "1010603", "1010604", "1010606", "1307056", "1307058", "1307061", "1307063", "1431076", "1431077",
        "1431083", "1431102", "1431104", "1432969", "1432971", "1542390", "1542391", "1542396", "1542997", "1542999",
        "1544851", "1544853", "1544854", "1544856", "1594650", "1594651", "1594655", "1597568", "1597570", "1597573",
        "1597575", "1655032", "1666338", "1666385", "1716057", "1716058", "1716063", "1716065", "1716067", "1716069",
        "1716071", "1716073", "1716075", "1716077", "1716079", "1716081", "1716083", "1716086", "1716090", "1864412",
        "1864414", "1996184", "1996185", "1996189", "1996192", "1996193", "2599846", "2599847", "2599851", "2639021",
        "2639023", "2639027", "2639029", "2639030", "2639031", "2639032", "2639033", "2639034", "2639036", "2639039",
        "2639041", "2639042", "2639043", "2639044", "2747481", "2747482",
        // methadone: ingredient, brand, product and pack concepts
        "6813", "152751", "202370", "218337", "670009", "864706", "864708", "864714", "864718", "864720",
        "864761", "864769", "864826", "864978", "864980", "864984", "991147", "991149", "1990745",
        // naltrexone: ingredient, brand, product and pack concepts
        "7243", "105069", "152092", "636556", "637213", "637216", "866331", "1483744", "1483746", "1483774",
        "1483780", "1551467", "1551468", "1551469", "1551474", "1806700",
        // disulfiram: ingredient, brand, product and pack concepts
        "3554", "151358", "197623", "197624", "199731", "210716",
        // acamprosate: ingredient, brand, product and pack concepts
        "82819", "152761", "835726",
    ];

    // HL7 confidentiality (restricted, very restricted) and sensitivity codes used in meta.security and securityLabel.
    private static readonly HashSet<string> SecurityCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "R", "V", "SPI", "BH", "ETH", "ETHUD", "GDIS", "HIV", "MH", "OPIOIDUD", "PSY", "PSYTHPN", "SDV", "SEX", "STD", "SUD",
    };

    private static readonly string[] ConceptProperties =
    [
        "code", "medicationCodeableConcept", "type", "category", "serviceType", "serviceCategory", "specialty",
        "reasonCode", "valueCodeableConcept", "orderDetail", "conclusionCode",
    ];

    private const string OidPrefix = "urn:oid:";

    private static readonly string[] LabTypes = ["Observation", "DiagnosticReport", "ServiceRequest"];

    [GeneratedRegex(
        @"\b(?:depression|depressive|major depress|anxiety|panic disorder|bipolar|schizo|psychosis|psychotic|psychiatr|psycholog|psychotherapy|post-?traumatic|ptsd|obsessive[- ]compulsive|attention[- ]deficit|adhd|autis|eating disorder|anorexia nervosa|bulimia|suicid|self[- ]?harm|mental health|mental disorder|behaviou?ral health|substance (?:use|abuse|dependence)|alcohol (?:use|abuse|dependence|withdrawal)|alcoholism|(?:opioid|cannabis|cocaine|stimulant|amphetamine|methamphetamine|sedative|hallucinogen|inhalant|alcohol|drug|nicotine|tobacco)[- ](?:use disorder|abuse|dependence)|personality disorder|borderline personality|mood disorder|dysthymi|adjustment disorder|acute stress|gender dysphoria|phq[- ]?[29]\b|gad[- ]?[27]\b|ivf\b|vasectom|tubal ligation|pregnan|abortion|miscarriage|contracept|infertility|fertility|in vitro fertili|obstetric|prenatal|antenatal|postpartum|chorionic gonadotropin|choriogonadotropin|hcg\b|sexually transmitted|hiv(?![a-z])|hpv(?![a-z])|human papilloma|rpr\b|vdrl|human immunodeficiency|chlamydi|gonorr|syphilis|treponema|trichomon|herpes simplex|genital herpes|genetic|genomic|brca|carrier screen|carrier status|karyotype|chromosom|trisomy|down(?:['\u2019]s)? syndrome|huntington(?:['\u2019]s)? (?:disease|chorea)|cystic fibrosis|sickle[- ]cell|klinefelter|turner(?:['\u2019]s)? syndrome|fragile[- ]x|muscular dystrophy|ha?emophilia|thalass|hereditary|gene mutation|myotonic dystrophy|spinal muscular atrophy|marfan|phenylketonuria|neurofibromatosis|prader[- ]willi|tay[- ]sachs|von willebrand|factor (?:v|5) leiden|ha?emochromatosis|familial hypercholesterol|porphyria|wilson(?:['\u2019]s)? disease|alpha[- ]?1[- ]antitrypsin|polycystic kidney|osteogenesis imperfecta|achondroplasia|ehlers[- ]danlos|spherocytosis|g6pd)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex SensitiveWording();

    // ICD-10-CM poisoning, toxic effect and asphyxiation codes whose intent digit says intentional self-harm.
    [GeneratedRegex(
        @"^(?:(?:T3[6-9]|T4\d|T5\d|T6[0-5]|T71)[0-9X]{2}2|T58[019]2)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex SelfHarmPoisoning();

    // The shape of an ICD-9-CM diagnosis code. Procedure codes in the same system have two digits before the dot, so a
    // dotted procedure code does not match.
    [GeneratedRegex(@"^(?:\d{3}|V\d{2}|E\d{3})(?:\.\d+|\d{0,2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Icd9Diagnosis();

    // ICD-9-CM procedures for sterilisation: male 63.7, and bilateral occlusion of the fallopian tubes 66.2 and 66.3.
    [GeneratedRegex(@"^(?:63\.7|66\.[23])\d?$", RegexOptions.CultureInvariant)]
    private static partial Regex Icd9Sterilisation();

    // Drug test wording counts only on laboratory records: the same words name ordinary allergies and medicines.
    [GeneratedRegex(
        @"\b(?:drug screen|drugs? of abuse|toxicology|cocaine|cannabinoid|THC\b|fentanyl|methamphetamine|benzodiazepine|opiates?\b|ethanol)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex DrugTestWording();

    /// <summary>Says whether one coded value belongs to a sensitive category, by its code or its wording.</summary>
    /// <param name="system">Coding system, when present.</param>
    /// <param name="code">Coded value, when present.</param>
    /// <param name="display">Human-readable name, when present.</param>
    /// <returns>True when the value is in a sensitive category.</returns>
    public static bool IsSensitiveCoding(string? system, string? code, string? display)
    {
        if (display is { Length: > 0 } && SensitiveWording().IsMatch(display))
            return true;
        if (system is null || code is not { Length: > 0 })
            return false;
        // Some sources name a coding system by its OID; read those as the C-CDA converter does.
        if (system.StartsWith(OidPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var oid = system[OidPrefix.Length..];
            if (oid == HcpcsOid)
                return IsSensitiveHcpcs(code);
            if (oid == Icd9ProcedureOid)
                return Icd9Sterilisation().IsMatch(code);
            if (CcdaConverter.Systems.TryGetValue(oid, out var named))
                system = named;
        }
        if (system.Contains("icd-9", StringComparison.OrdinalIgnoreCase))
        {
            var plain = code.Replace(".", "", StringComparison.Ordinal);
            return Icd9Sterilisation().IsMatch(code)
                || Icd9Diagnosis().IsMatch(code)
                    && Icd9Prefixes.Any(p => plain.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        }
        if (system.Contains("icd-10", StringComparison.OrdinalIgnoreCase))
        {
            // ICD-10-PCS is a procedure system whose letters mean something else.
            if (system.Contains("pcs", StringComparison.OrdinalIgnoreCase))
                return false;
            var plain = code.Replace(".", "", StringComparison.Ordinal);
            return Icd10Prefixes.Any(p => plain.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                || SelfHarmPoisoning().IsMatch(plain);
        }
        if (system.Contains("snomed", StringComparison.OrdinalIgnoreCase))
            return SnomedCodes.Contains(code);
        if (system.Contains("rxnorm", StringComparison.OrdinalIgnoreCase))
            return RxNormCodes.Contains(code);
        if (system.Contains("hcpcs", StringComparison.OrdinalIgnoreCase))
            return IsSensitiveHcpcs(code);
        // Some sources send HCPCS Level II codes under the CPT system.
        if (system.Contains("cpt", StringComparison.OrdinalIgnoreCase))
            return IsSensitiveCpt(code) || IsSensitiveHcpcs(code);
        return system.Contains("loinc", StringComparison.OrdinalIgnoreCase) && LoincCodes.Contains(code);
    }

    /// <summary>
    /// Says whether a FHIR resource is sensitive, reading every coding and text of its concepts and categories, its
    /// components, its evidence, its contained resources, the entries of a list and its security labels.
    /// </summary>
    /// <param name="type">FHIR resource type.</param>
    /// <param name="resource">The root of the FHIR resource.</param>
    /// <returns>True when any part of the resource is in a sensitive category.</returns>
    public static bool IsSensitive(string type, JsonElement resource)
    {
        if (resource.ValueKind != JsonValueKind.Object)
            return false;
        if (
            Items(resource, "meta").SelectMany(m => Items(m, "security")).Any(IsSecurityLabel)
            || Items(resource, "securityLabel").SelectMany(l => Items(l, "coding").Append(l)).Any(IsSecurityLabel)
        )
            return true;

        var concepts = new[] { resource }
            .Concat(Items(resource, "component"))
            .Concat(Items(resource, "contained"))
            .SelectMany(part => ConceptProperties.SelectMany(name => Items(part, name)))
            .Concat(Items(resource, "diagnosis").SelectMany(d => Items(d, "diagnosisCodeableConcept")))
            .Concat(Items(resource, "item").SelectMany(i => Items(i, "productOrService")))
            .Concat(Items(resource, "evidence").SelectMany(e => Items(e, "code")));
        var values = new List<(string? System, string? Code, string? Display)>();
        foreach (var concept in concepts)
        {
            values.Add((null, null, Text(concept, "text")));
            foreach (var coding in Items(concept, "coding").Append(concept))
                values.Add((Text(coding, "system"), Text(coding, "code"), Text(coding, "display")));
        }
        // A contained Medication may name its drug only under its ingredients.
        var ingredients = Items(resource, "contained").SelectMany(c => Items(c, "ingredient")).ToList();
        foreach (var concept in ingredients.SelectMany(i => Items(i, "itemCodeableConcept")))
        {
            values.Add((null, null, Text(concept, "text")));
            foreach (var coding in Items(concept, "coding"))
                values.Add((Text(coding, "system"), Text(coding, "code"), Text(coding, "display")));
        }
        foreach (
            var reference in Items(resource, "medicationReference")
                .Concat(Items(resource, "reasonReference"))
                .Concat(Items(resource, "evidence").SelectMany(e => Items(e, "detail")))
                .Concat(ingredients.SelectMany(i => Items(i, "itemReference")))
        )
            values.Add((null, null, Text(reference, "display")));
        if (type == "DocumentReference")
        {
            values.Add((null, null, Text(resource, "description")));
            foreach (var content in Items(resource, "content"))
                foreach (var attachment in Items(content, "attachment"))
                    values.Add((null, null, Text(attachment, "title")));
        }

        if (type == "List" && ListsSensitiveEntry(resource))
            return true;

        if (type.StartsWith("Medication", StringComparison.Ordinal) && HasUnnamedMedicine(resource))
            return true;

        return values.Any(v =>
            IsSensitiveCoding(v.System, v.Code, v.Display)
            || FhirFields.LooksSensitiveMedication(type, v.Display)
            || LabTypes.Contains(type) && v.Display is { } d && DrugTestWording().IsMatch(d)
        );
    }

    // A medicine given only as a code, such as an RxNorm number, could be any medicine, so it counts as sensitive.
    private static bool HasUnnamedMedicine(JsonElement resource)
    {
        if (Items(resource, "medicationReference").Any(r => !string.IsNullOrWhiteSpace(Text(r, "display"))))
            return false;
        var parts = Items(resource, "contained").Prepend(resource).ToList();
        return parts
            .SelectMany(p => Items(p, "medicationCodeableConcept").Concat(Items(p, "code")))
            .Concat(parts.SelectMany(p => Items(p, "ingredient")).SelectMany(i => Items(i, "itemCodeableConcept")))
            .Any(concept =>
                string.IsNullOrWhiteSpace(Text(concept, "text"))
                && Items(concept, "coding").Any(c => Text(c, "code") is not null)
                && Items(concept, "coding").All(c => string.IsNullOrWhiteSpace(Text(c, "display")))
            );
    }

    // A list names its entries only by their display text. Medicine names count except on allergies, as on the records
    // themselves.
    private static bool ListsSensitiveEntry(JsonElement list)
    {
        var allergies = Items(list, "code")
            .SelectMany(c => Items(c, "coding"))
            .Any(c => Text(c, "code") == "48765-2");
        return Items(list, "entry")
            .SelectMany(e => Items(e, "item"))
            .Any(item =>
                Text(item, "display") is { } display
                && (
                    IsSensitiveCoding(null, null, display)
                    || !allergies
                        && Text(item, "reference")?.StartsWith("AllergyIntolerance/", StringComparison.Ordinal) != true
                        && FhirFields.LooksSensitiveMedication("MedicationStatement", display)
                )
            );
    }

    private static bool IsSecurityLabel(JsonElement coding) =>
        Text(coding, "code") is { } code
        && SecurityCodes.Contains(code)
        && (
            Text(coding, "system") is not { } system
            || system.Contains("Confidentiality", StringComparison.OrdinalIgnoreCase)
            || system.Contains("ActCode", StringComparison.OrdinalIgnoreCase)
        );

    // The objects under a property, whether it holds one or an array.
    private static IEnumerable<JsonElement> Items(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
            return [];
        return value.ValueKind switch
        {
            JsonValueKind.Array => value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Object),
            JsonValueKind.Object => [value],
            _ => [],
        };
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
