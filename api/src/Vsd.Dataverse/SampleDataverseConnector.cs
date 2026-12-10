using System.Security.Cryptography;
using System.Text;

namespace Vsd.Dataverse;

/// <summary>
/// In-memory environment that mirrors what the trade license sample expects to find in a real Dev org.
/// Lets the designer, tests and demos run without Dataverse. Deliberately contains one drift
/// (vsd_tradelicense.vsd_expirydate is Date and time while the sample binds it as Date only).
/// </summary>
public sealed class SampleDataverseConnector : IDataverseConnector
{
    public bool IsConfigured => true;

    public Task<DataverseIdentity> WhoAmIAsync(CancellationToken ct = default) =>
        Task.FromResult(new DataverseIdentity(Id("user:vsd-designer"), Id("org:sample"), Id("bu:Economic Development Department")));

    public Task<IReadOnlyList<DataverseTableInfo>> ListTablesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DataverseTableInfo>>(
            Metadata.Tables.Select(t => new DataverseTableInfo(t.LogicalName, t.DisplayName.En, t.IsCustom)).ToList());

    public Task<CatalogMetadata> ReadMetadataAsync(MetadataImportOptions options, CancellationToken ct = default) =>
        Task.FromResult(Metadata);

    public Task<OrgDirectory> ReadOrgAsync(CancellationToken ct = default) => Task.FromResult(Org);

    /// <summary>Stable GUID for a sample object, so ids survive restarts and tests can rely on them.</summary>
    public static Guid Id(string key) => new(MD5.HashData(Encoding.UTF8.GetBytes(key)));

    // ---------- metadata ----------

    private static CatalogLabel L(string en, string? ar = null) => new(en, ar);

    private static CatalogColumn Col(string name, string en, string dvType, string? type, bool custom = true, bool required = false,
        IReadOnlyList<string>? targets = null, IReadOnlyList<CatalogOption>? options = null, string? optionSet = null, bool? global = null, string? ar = null, int? maxLength = null) =>
        new(name, L(en, ar), dvType, type, custom, required, maxLength, null, targets, optionSet, global, options);

    private static readonly CatalogOption[] StateOptions = [new(0, L("Active", "نشط")), new(1, L("Inactive", "غير نشط"))];
    private static readonly CatalogOption[] StatusOptions = [new(1, L("Active", "نشط"), 0), new(2, L("Inactive", "غير نشط"), 1)];

    private static CatalogTable Table(string name, string en, string ar, bool custom, string primaryName,
        IReadOnlyList<CatalogColumn> columns, IReadOnlyList<CatalogRelationship>? rels = null, IReadOnlyList<CatalogForm>? forms = null, bool detail = true) =>
        new(name, L(en, ar), custom, false, name + "id", primaryName, "userOrTeam", detail, columns, rels ?? [], forms ?? []);

    private static CatalogForm Form(string table, string name, string type) => new(Id($"form:{table}:{name}"), name, type);

    private static CatalogTable Listed(string name, string en, bool custom = false) =>
        new(name, L(en), custom, !custom, name + "id", "name", "userOrTeam", false, [], [], []);

    public static readonly CatalogMetadata Metadata = new(
        [
            Table("account", "Account", "الحساب", false, "name",
            [
                Col("name", "Account name", "String", "string", custom: false, required: true, ar: "اسم الحساب", maxLength: 160),
                Col("accountnumber", "Account number", "String", "string", custom: false, maxLength: 20),
                Col("vsd_region", "Region", "Picklist", "choice", options: [new(1, L("North", "الشمال")), new(2, L("South", "الجنوب"))], optionSet: "vsd_region", global: true, ar: "المنطقة"),
                Col("primarycontactid", "Primary contact", "Lookup", "lookup", custom: false, targets: ["contact"]),
                Col("statecode", "Status", "State", "choice", custom: false, options: StateOptions),
                Col("statuscode", "Status reason", "Status", "choice", custom: false, options: StatusOptions),
            ],
            [new("account_primary_contact", "manyToOne", "contact", "primarycontactid"), new("vsd_account_tradelicense", "oneToMany", "vsd_tradelicense", "vsd_accountid")],
            [Form("account", "Account", "main"), Form("account", "Account quick create", "quickCreate")]),

            Table("contact", "Contact", "جهة الاتصال", false, "fullname",
            [
                Col("fullname", "Full name", "String", "string", custom: false, ar: "الاسم الكامل", maxLength: 160),
                Col("emailaddress1", "Email", "String", "string", custom: false, maxLength: 100),
                Col("mobilephone", "Mobile phone", "String", "string", custom: false, maxLength: 50),
                Col("vsd_nationalid", "National ID", "String", "string", ar: "رقم الهوية", maxLength: 20),
                Col("parentcustomerid", "Company name", "Customer", "lookup", custom: false, targets: ["account", "contact"]),
            ],
            [new("contact_customer_accounts", "manyToOne", "account", "parentcustomerid")],
            [Form("contact", "Contact", "main"), Form("contact", "Portal contact", "main")]),

            Table("vsd_tradelicense", "Trade license", "الرخصة التجارية", true, "vsd_name",
            [
                Col("vsd_name", "Name", "String", "string", required: true, maxLength: 100),
                Col("vsd_licensenumber", "License number", "String", "string", ar: "رقم الرخصة", maxLength: 50),
                Col("vsd_expirydate", "Expiry date", "DateTime", "datetime", ar: "تاريخ الانتهاء"),
                Col("vsd_accountid", "Account", "Lookup", "lookup", targets: ["account"]),
                Col("vsd_activity", "Business activity", "Picklist", "choice", options: [new(1, L("Retail", "تجزئة")), new(2, L("Food", "أغذية")), new(3, L("Industrial", "صناعي"))], optionSet: "vsd_tradelicense_vsd_activity", global: false),
                Col("vsd_lastinspection", "Last inspection", "DateTime", "date"),
                Col("statecode", "Status", "State", "choice", custom: false, options: StateOptions),
                Col("statuscode", "Status reason", "Status", "choice", custom: false,
                    options: [.. StatusOptions, new(100000001, L("Suspended", "موقوفة"), 1)]),
            ],
            [new("vsd_account_tradelicense", "manyToOne", "account", "vsd_accountid")],
            [Form("vsd_tradelicense", "Trade license", "main"), Form("vsd_tradelicense", "Trade license quick view", "quickView")]),

            Table("vsd_activity", "Business activity", "النشاط التجاري", true, "vsd_name",
            [
                Col("vsd_name", "Name", "String", "string", required: true, maxLength: 100),
                Col("vsd_code", "Code", "String", "string", maxLength: 20),
            ],
            forms: [Form("vsd_activity", "Business activity", "main")]),

            Table("vsd_payment", "Payment", "الدفع", true, "vsd_name",
            [
                Col("vsd_name", "Name", "String", "string", required: true, maxLength: 100),
                Col("vsd_amount", "Amount", "Money", "money"),
                Col("vsd_method", "Method", "Picklist", "choice", options: [new(1, L("Card", "بطاقة")), new(2, L("Bank transfer", "تحويل بنكي"))], optionSet: "vsd_paymentmethod", global: true),
                Col("vsd_reference", "Gateway reference", "String", "string", maxLength: 100),
            ],
            forms: [Form("vsd_payment", "Payment", "main")]),

            Table("annotation", "Note", "ملاحظة", false, "subject",
            [
                Col("subject", "Title", "String", "string", custom: false),
                Col("notetext", "Description", "Memo", "memo", custom: false),
                Col("objectid", "Regarding", "Lookup", "lookup", custom: false, targets: ["account", "contact", "vsd_tradelicense"]),
            ]),

            Listed("businessunit", "Business Unit"),
            Listed("email", "Email"),
            Listed("queue", "Queue"),
            Listed("systemuser", "User"),
            Listed("task", "Task"),
            Listed("team", "Team"),
        ],
        [
            new("vsd_region", L("Region", "المنطقة"), true, [new(1, L("North", "الشمال")), new(2, L("South", "الجنوب"))]),
            new("vsd_paymentmethod", L("Payment method", "طريقة الدفع"), true, [new(1, L("Card", "بطاقة")), new(2, L("Bank transfer", "تحويل بنكي"))]),
        ]);

    // ---------- org ----------

    private static readonly (string Name, string Title, string Bu, int Load)[] People =
    [
        ("Omar Saleh", "Senior reviewer", "North region", 3),
        ("Layla Nasser", "Reviewer", "North region", 6),
        ("Yousef Karim", "Reviewer", "North region", 2),
        ("Huda Rahman", "Reviewer", "South region", 4),
        ("Tariq Aziz", "Reviewer", "South region", 5),
        ("Rami Haddad", "Field inspector", "Licensing", 1),
        ("Nadia Fares", "Field inspector", "Licensing", 3),
        ("Sara Ibrahim", "Licensing manager", "Licensing", 7),
        ("Faisal Omar", "Licensing manager", "Licensing", 2),
        ("Khalid Al Mansoori", "Director of licensing", "Licensing", 1),
        ("Mona Saeed", "Legal advisor", "Licensing", 2),
    ];

    private static Guid Bu(string name) => Id("bu:" + name);
    private static Guid User(string name) => Id("user:" + name);

    public static readonly OrgDirectory Org = new(
        [
            new(Bu("Economic Development Department"), "Economic Development Department", null),
            new(Bu("Licensing"), "Licensing", Bu("Economic Development Department")),
            new(Bu("North region"), "North region", Bu("Licensing")),
            new(Bu("South region"), "South region", Bu("Licensing")),
        ],
        [
            new(Id("team:Reviewers – North"), "Reviewers – North", "owner", Bu("North region"), false, null, [User("Omar Saleh"), User("Layla Nasser"), User("Yousef Karim")]),
            new(Id("team:Reviewers – South"), "Reviewers – South", "owner", Bu("South region"), false, null, [User("Huda Rahman"), User("Tariq Aziz")]),
            new(Id("team:Licensing managers"), "Licensing managers", "owner", Bu("Licensing"), true, null, [User("Sara Ibrahim"), User("Faisal Omar")]),
            new(Id("team:Licensing staff"), "Licensing staff", "aadGroup", Bu("Licensing"), false, "6a1f5f0e-0000-4000-8000-00000000a001", []),
        ],
        new[] { "Auditor (read only)", "Basic User", "Director flag", "Environment Maker", "Field inspector", "Licensing manager", "System Administrator" }
            .Select(n => new OrgSecurityRole(Id("role:" + n), n, n is "Auditor (read only)" or "Director flag" or "Field inspector" or "Licensing manager"))
            .ToList(),
        People.Select(p => new OrgUser(User(p.Name), p.Name, p.Name.ToLowerInvariant().Replace(' ', '.') + "@example.gov", p.Title, Bu(p.Bu), p.Load)).ToList(),
        [
            new(Id("webrole:Administrators"), "Administrators", "Licensing portal"),
            new(Id("webrole:Anonymous Users"), "Anonymous Users", "Licensing portal"),
            new(Id("webrole:Authenticated Users"), "Authenticated Users", "Licensing portal"),
        ]);
}
