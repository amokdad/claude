using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// Page copy (HTML + Liquid + a little JavaScript) for the applicant side of a service on Power Pages:
/// "My requests", the read-only request page with comments and attachments, and the extra behaviour of a step page the
/// applicant comes back to (resubmit after a return, confirm they read the result). Liquid queries run under the site's
/// table permissions, so an applicant only ever sees their own requests. Every text is English and Arabic; the page
/// switches with the site language and turns right-to-left in Arabic.
/// </summary>
public static class PortalTemplates
{
    /// <summary>What the generator's "dashboard" block says about the service.</summary>
    public sealed record Dashboard(
        string CaseTable,
        string EntitySet,
        string ApplicantColumn,
        string NumberColumn,
        string? StatusColumn,
        string StepColumn,
        string ApplicantActionColumn,
        IReadOnlyList<long> HiddenStatusValues,
        IReadOnlyList<Step> Steps,
        string? StartPage,
        string ListPage,
        string DetailsPage);

    public sealed record Step(string Id, string En, string Ar, bool WaitsForApplicant, string? Page);

    public sealed record Field(string Column, string En, string Ar, string Type);

    public sealed record Outcome(string Id, string En, string Ar);

    /// <summary>Reads the generator's dashboard block; page paths are turned into the site's URLs by <paramref name="url"/>.</summary>
    public static Dashboard? ReadDashboard(JsonNode? node, string entitySet, Func<string?, string?> url, string listPage, string detailsPage)
    {
        if (node is not JsonObject d || (string?)d["caseTable"] is not { } table) return null;
        static string Text(JsonNode? label, string lang, string fallback) => (string?)label?[lang] is { Length: > 0 } t ? t : fallback;
        var steps = (d["steps"] as JsonArray ?? []).OfType<JsonObject>().Select(s => new Step(
            (string?)s["id"] ?? "",
            Text(s["name"], "en", (string?)s["id"] ?? ""),
            Text(s["name"], "ar", Text(s["name"], "en", (string?)s["id"] ?? "")),
            (bool?)s["waitsForApplicant"] ?? false,
            url((string?)s["page"]))).Where(s => s.Id.Length > 0).ToList();
        return new Dashboard(table, entitySet,
            (string?)d["applicantColumn"] ?? "vsd_applicantid",
            (string?)d["numberColumn"] ?? "vsd_requestid",
            (string?)d["statusColumn"],
            (string?)d["stepColumn"] ?? "vsd_currentstepid",
            (string?)d["applicantActionColumn"] ?? "vsd_applicantaction",
            (d["hiddenStatusValues"] as JsonArray ?? []).Select(v => (long?)v).OfType<long>().ToList(),
            steps,
            url((string?)d["startPage"]),
            listPage,
            detailsPage);
    }

    private static string H(string s) => WebUtility.HtmlEncode(s);

    /// <summary>A Liquid string literal (single quotes).</summary>
    private static string Q(string s) => "'" + s.Replace("\\", "", StringComparison.Ordinal).Replace("'", "", StringComparison.Ordinal) + "'";

    private static string T(string en, string ar) => $"{{% if vsdAr %}}{H(ar)}{{% else %}}{H(en)}{{% endif %}}";

    private const string LanguageSetup =
        "{% assign vsdAr = false %}{% if website.selected_language.code contains 'ar' %}{% assign vsdAr = true %}{% endif %}";

    private const string Styles = """
<style>
.vsd-page{padding-block:24px;max-inline-size:1100px}
.vsd-page h2{margin-block:0 16px}
.vsd-card{border:1px solid #e1e1e1;border-radius:8px;padding:16px 20px;margin-block-end:16px;background:#fff}
.vsd-badge{display:inline-block;border-radius:12px;padding:2px 10px;font-size:12px;background:#eef3fb;color:#1f4e8c}
.vsd-badge.vsd-action{background:#fff4ce;color:#7a5400}
.vsd-badge.vsd-done{background:#e5f4e5;color:#1d6b1d}
.vsd-fields{display:grid;grid-template-columns:minmax(140px,30%) 1fr;gap:8px 16px;margin:0}
.vsd-fields dt{font-weight:600;color:#505050}
.vsd-fields dd{margin:0;white-space:pre-wrap;overflow-wrap:anywhere}
.vsd-note{border-block-end:1px solid #eee;padding-block:10px}
.vsd-note:last-child{border-block-end:0}
.vsd-note small{color:#707070}
.vsd-actions{display:flex;gap:8px;flex-wrap:wrap;margin-block-start:12px}
.vsd-error{color:#a4262c;margin-block-start:8px}
.vsd-table{inline-size:100%}
.vsd-table th,.vsd-table td{padding:8px;text-align:start;vertical-align:top}
</style>
""";

    /// <summary>Anti-forgery token + JSON call to the portal Web API, shared by the pages that write.</summary>
    private const string WebApiScript = """
<script>
window.vsdApi = window.vsdApi || function (method, url, body) {
  function token() {
    return new Promise(function (resolve, reject) {
      if (window.shell && shell.getTokenDeferred) { shell.getTokenDeferred().done(resolve).fail(function () { reject(new Error('token')); }); return; }
      fetch('/_layout/tokenhtml').then(function (r) { return r.text(); }).then(function (t) {
        var m = t.match(/value="([^"]+)"/); m ? resolve(m[1]) : reject(new Error('token'));
      }, reject);
    });
  }
  return token().then(function (t) {
    return fetch(url, {
      method: method,
      headers: { '__RequestVerificationToken': t, 'Content-Type': 'application/json', 'X-Requested-With': 'XMLHttpRequest' },
      body: body ? JSON.stringify(body) : undefined
    });
  }).then(function (r) {
    if (r.ok) return r;
    return r.text().then(function (t) {
      var msg = t;
      try { var j = JSON.parse(t); msg = (j.error && (j.error.message || (j.error.innererror && j.error.innererror.message))) || t; } catch (e) { }
      throw new Error(msg || ('HTTP ' + r.status));
    });
  });
};
</script>
""";

    /// <summary>Liquid that prints the request's status: the status choice when the service has one, else the step(s) it is at.</summary>
    private static string StatusLiquid(Dashboard d, string record)
    {
        var sb = new StringBuilder();
        sb.Append($"{{% assign vsdSteps = {record}.{d.StepColumn} | default: '' | split: ',' %}}");
        sb.Append("{% assign vsdWaiting = '' %}");
        foreach (var s in d.Steps.Where(s => s.WaitsForApplicant))
            sb.Append($"{{% if vsdSteps contains {Q(s.Id)} %}}{{% assign vsdWaiting = {Q(s.Id)} %}}{{% endif %}}");
        if (d.StatusColumn is { } status)
        {
            var hidden = string.Join(" or ", d.HiddenStatusValues.Select(v => $"{record}.{status}.value == {v}"));
            sb.Append($"{{% if {record}.{status} %}}");
            if (hidden.Length > 0) sb.Append($"{{% if {hidden} %}}<span class=\"vsd-badge\">{T("In progress", "قيد المعالجة")}</span>{{% else %}}");
            sb.Append($"<span class=\"vsd-badge\">{{{{ {record}.{status}.label | escape }}}}</span>");
            if (hidden.Length > 0) sb.Append("{% endif %}");
            sb.Append("{% else %}");
        }
        sb.Append($"{{% if {record}.{d.StepColumn} == blank %}}<span class=\"vsd-badge vsd-done\">{T("Closed", "مغلق")}</span>{{% else %}}");
        sb.Append("{% for vsdStep in vsdSteps %}{% case vsdStep %}");
        foreach (var s in d.Steps)
            sb.Append($"{{% when {Q(s.Id)} %}}<span class=\"vsd-badge\">{T(s.En, s.Ar)}</span> ");
        sb.Append($"{{% else %}}<span class=\"vsd-badge\">{T("In progress", "قيد المعالجة")}</span> {{% endcase %}}{{% endfor %}}{{% endif %}}");
        if (d.StatusColumn is not null) sb.Append("{% endif %}");
        sb.Append($"{{% if vsdWaiting != '' %}} <span class=\"vsd-badge vsd-action\">{T("Action needed", "مطلوب إجراء منك")}</span>{{% endif %}}");
        return sb.ToString();
    }

    /// <summary>Link to the step page the request is waiting on (Liquid; uses vsdWaiting from <see cref="StatusLiquid"/>).</summary>
    private static string WaitingLinkLiquid(Dashboard d, string idExpression, bool button)
    {
        var sb = new StringBuilder("{% case vsdWaiting %}");
        foreach (var s in d.Steps.Where(s => s.WaitsForApplicant && s.Page is not null))
            sb.Append($"{{% when {Q(s.Id)} %}}<a class=\"{(button ? "btn btn-primary" : "")}\" href=\"{s.Page}?id={{{{ {idExpression} }}}}\">{T(s.En, s.Ar)}</a>");
        sb.Append("{% endcase %}");
        return sb.ToString();
    }

    public static string MyRequests(Dashboard d)
    {
        var status = d.StatusColumn is { } sc ? $"<attribute name=\"{sc}\" />" : "";
        var startLink = d.StartPage is { } start ? $"<a class=\"btn btn-primary\" href=\"{start}\">{T("New request", "طلب جديد")}</a>" : "";
        return $$$"""
{{{LanguageSetup}}}{{{Styles}}}
<div class="container vsd-page" {% if vsdAr %}dir="rtl"{% endif %}>
<h2>{{{T("My requests", "طلباتي")}}}</h2>
{% fetchxml vsdMine %}
<fetch mapping="logical" count="50">
  <entity name="{{{d.CaseTable}}}">
    <attribute name="{{{d.CaseTable}}}id" /><attribute name="{{{d.NumberColumn}}}" /><attribute name="{{{d.StepColumn}}}" />{{{status}}}
    <attribute name="createdon" /><attribute name="modifiedon" />
    <filter><condition attribute="{{{d.ApplicantColumn}}}" operator="eq" value="{{ user.id }}" /></filter>
    <order attribute="createdon" descending="true" />
  </entity>
</fetch>
{% endfetchxml %}
{% if vsdMine.results.entities.size > 0 %}
<div class="vsd-card">
<table class="vsd-table">
  <thead><tr><th>{{{T("Request", "الطلب")}}}</th><th>{{{T("Status", "الحالة")}}}</th><th>{{{T("Submitted", "تاريخ التقديم")}}}</th><th>{{{T("Last update", "آخر تحديث")}}}</th><th></th></tr></thead>
  <tbody>
  {% for r in vsdMine.results.entities %}
    <tr>
      <td><a href="{{{d.DetailsPage}}}?id={{ r.id }}">{{ r.{{{d.NumberColumn}}} | default: r.id | escape }}</a></td>
      <td>{{{StatusLiquid(d, "r")}}}</td>
      <td>{{ r.createdon | date: 'yyyy-MM-dd' }}</td>
      <td>{{ r.modifiedon | date: 'yyyy-MM-dd HH:mm' }}</td>
      <td>{{{WaitingLinkLiquid(d, "r.id", button: false)}}}</td>
    </tr>
  {% endfor %}
  </tbody>
</table>
</div>
{% else %}
<div class="vsd-card">{{{T("You have no requests yet.", "لا توجد لديك طلبات بعد.")}}}</div>
{% endif %}
{{{startLink}}}
</div>
""";
    }

    private static string FieldValue(Field f, string record, string table)
    {
        var v = $"{record}.{f.Column}";
        return f.Type switch
        {
            "Choice" or "Radio" or "Dropdown" or "Select" => $"{{{{ {v}.label | escape }}}}",
            "MultiChoice" or "Checkboxes" => $"{{% for o in {v} %}}{{{{ o.label | escape }}}}{{% unless forloop.last %}}, {{% endunless %}}{{% endfor %}}",
            "Lookup" => $"{{{{ {v}.name | escape }}}}",
            "Boolean" or "Toggle" or "Checkbox" => $"{{% if {v} == true %}}{T("Yes", "نعم")}{{% elsif {v} == false %}}{T("No", "لا")}{{% endif %}}",
            "Date" => $"{{{{ {v} | date: 'yyyy-MM-dd' }}}}",
            "Datetime" or "DateTime" => $"{{{{ {v} | date: 'yyyy-MM-dd HH:mm' }}}}",
            "File" or "Image" => $"{{% if {v} %}}<a href=\"/File/download.aspx?Entity={table}&amp;Attribute={f.Column}&amp;Id={{{{ {record}.id }}}}\">{T("Download", "تنزيل")}</a>{{% endif %}}",
            _ => $"{{{{ {v} | escape }}}}",
        };
    }

    public static string RequestDetails(Dashboard d, IReadOnlyList<Field> fields)
    {
        var dl = string.Concat(fields.Select(f => $"<dt>{T(f.En, f.Ar)}</dt><dd>{FieldValue(f, "vsdReq", d.CaseTable)}</dd>"));
        return $$$"""
{{{LanguageSetup}}}{{{Styles}}}{{{WebApiScript}}}
<div class="container vsd-page" {% if vsdAr %}dir="rtl"{% endif %}>
<p><a href="{{{d.ListPage}}}">{{{T("← My requests", "→ طلباتي")}}}</a></p>
{% assign vsdId = request.params.id %}
{% if vsdId and vsdId != '' %}{% assign vsdReq = entities['{{{d.CaseTable}}}'][vsdId] %}{% endif %}
{% if vsdReq %}
<h2>{{{T("Request", "الطلب")}}} {{ vsdReq.{{{d.NumberColumn}}} | escape }}</h2>
<div class="vsd-card">
  <div>{{{StatusLiquid(d, "vsdReq")}}}</div>
  <p><small>{{{T("Submitted", "تاريخ التقديم")}}}: {{ vsdReq.createdon | date: 'yyyy-MM-dd HH:mm' }} · {{{T("Last update", "آخر تحديث")}}}: {{ vsdReq.modifiedon | date: 'yyyy-MM-dd HH:mm' }}</small></p>
  {% if vsdWaiting != '' %}
  <p>{{{T("This request is waiting for you.", "هذا الطلب بانتظار إجراء منك.")}}}</p>
  <div class="vsd-actions">{{{WaitingLinkLiquid(d, "vsdReq.id", button: true)}}}</div>
  {% endif %}
</div>
<div class="vsd-card">
  <h3>{{{T("What you submitted", "البيانات المقدمة")}}}</h3>
  <dl class="vsd-fields">{{{dl}}}</dl>
</div>
<div class="vsd-card">
  <h3>{{{T("Comments and attachments", "التعليقات والمرفقات")}}}</h3>
  {% fetchxml vsdNotes %}
  <fetch mapping="logical">
    <entity name="annotation">
      <attribute name="annotationid" /><attribute name="subject" /><attribute name="notetext" /><attribute name="filename" /><attribute name="createdon" />
      <filter><condition attribute="objectid" operator="eq" value="{{ vsdReq.id }}" /></filter>
      <order attribute="createdon" descending="false" />
    </entity>
  </fetch>
  {% endfetchxml %}
  {% assign vsdShown = 0 %}
  {% for n in vsdNotes.results.entities %}
    {% assign vsdText = n.notetext | default: '' %}
    {% if vsdText contains '*WEB*' %}
      {% assign vsdShown = vsdShown | plus: 1 %}
      <div class="vsd-note">
        <small>{{ n.createdon | date: 'yyyy-MM-dd HH:mm' }}{% if n.subject %} · {{ n.subject | escape }}{% endif %}</small>
        <div>{{ vsdText | remove_first: '*WEB*' | strip | escape | newline_to_br }}</div>
        {% if n.filename %}<a href="/_entity/annotation/{{ n.id }}">{{ n.filename | escape }}</a>{% endif %}
      </div>
    {% endif %}
  {% endfor %}
  {% if vsdShown == 0 %}<p>{{{T("No comments yet.", "لا توجد تعليقات بعد.")}}}</p>{% endif %}
  {% unless vsdReq.{{{d.StepColumn}}} == blank %}
  <form id="vsd-comment" onsubmit="return false">
    <label for="vsd-comment-text">{{{T("Add a comment", "أضف تعليقاً")}}}</label>
    <textarea id="vsd-comment-text" class="form-control" rows="3"></textarea>
    <label for="vsd-comment-file">{{{T("Attach a file (optional)", "إرفاق ملف (اختياري)")}}}</label>
    <input id="vsd-comment-file" type="file" class="form-control" />
    <div class="vsd-actions"><button type="button" class="btn btn-primary" id="vsd-comment-send">{{{T("Send", "إرسال")}}}</button></div>
    <div class="vsd-error" id="vsd-comment-error" role="alert"></div>
  </form>
  <script>
  (function () {
    var btn = document.getElementById('vsd-comment-send');
    btn.addEventListener('click', function () {
      var text = document.getElementById('vsd-comment-text').value.trim();
      var file = document.getElementById('vsd-comment-file').files[0];
      var err = document.getElementById('vsd-comment-error');
      err.textContent = '';
      if (!text && !file) { err.textContent = {% if vsdAr %}'اكتب تعليقاً أو أرفق ملفاً.'{% else %}'Write a comment or attach a file.'{% endif %}; return; }
      if (file && file.size > 10 * 1024 * 1024) { err.textContent = {% if vsdAr %}'الحد الأقصى لحجم الملف 10 ميغابايت.'{% else %}'Files can be up to 10 MB.'{% endif %}; return; }
      btn.disabled = true;
      var note = { subject: {% if vsdAr %}'تعليق من مقدم الطلب'{% else %}'Comment from the applicant'{% endif %}, notetext: '*WEB* ' + text };
      note['objectid_{{{d.CaseTable}}}@odata.bind'] = '/{{{d.EntitySet}}}({{ vsdReq.id }})';
      var ready = file ? new Promise(function (resolve, reject) {
        var reader = new FileReader();
        reader.onload = function () { note.filename = file.name; note.mimetype = file.type || 'application/octet-stream'; note.documentbody = String(reader.result).split(',')[1]; resolve(); };
        reader.onerror = reject;
        reader.readAsDataURL(file);
      }) : Promise.resolve();
      ready.then(function () { return vsdApi('POST', '/_api/annotations', note); })
        .then(function () { location.reload(); })
        .catch(function (e) { err.textContent = e.message; btn.disabled = false; });
    });
  })();
  </script>
  {% endunless %}
</div>
{% else %}
<div class="vsd-card">{{{T("This request was not found, or it is not yours.", "لم يتم العثور على هذا الطلب، أو أنه ليس لك.")}}}</div>
{% endif %}
</div>
""";
    }

    /// <summary>
    /// Extra copy under the form of a step page the applicant comes back to. An editable form gets the hidden
    /// applicant-action field filled on submit (one button per outcome when there are several); a read-only form gets one
    /// button per outcome that records the answer through the Web API. Either way the workflow moves on.
    /// </summary>
    public static string StepActions(Dashboard d, string stepId, string formMode, IReadOnlyList<Outcome> outcomes)
    {
        var buttons = string.Concat(outcomes.Select(o =>
            $"<button type=\"button\" class=\"btn btn-primary vsd-outcome\" data-outcome=\"{H(o.Id)}\">{T(o.En, o.Ar)}</button>"));
        var common = $$$"""
{{{LanguageSetup}}}{{{Styles}}}{{{WebApiScript}}}
<div class="vsd-page" {% if vsdAr %}dir="rtl"{% endif %}>
  <div class="vsd-actions" id="vsd-step-actions">{{{buttons}}}</div>
  <div class="vsd-error" id="vsd-step-error" role="alert"></div>
  <p><a href="{{{d.DetailsPage}}}?id={{ request.params.id | escape }}">{{{T("Back to my request", "العودة إلى طلبي")}}}</a></p>
</div>
""";
        var column = d.ApplicantActionColumn;
        if (formMode == "Edit")
            return common + $$$"""
<script>
(function () {
  var step = '{{{stepId}}}';
  var outcomes = document.querySelectorAll('#vsd-step-actions .vsd-outcome');
  function field() { return document.getElementById('{{{column}}}'); }
  function ready() {
    var f = field();
    if (!f) return setTimeout(ready, 200);
    var cell = f.closest('td') || f.closest('.cell') || f.parentElement;
    if (cell) cell.style.display = 'none';
    var submit = document.querySelector('#UpdateButton, #InsertButton, input[type=submit].submit-btn, button[type=submit]');
    if (outcomes.length <= 1) {
      document.getElementById('vsd-step-actions').style.display = 'none';
      var only = outcomes.length === 1 ? outcomes[0].getAttribute('data-outcome') : '';
      var form = f.form;
      if (form) form.addEventListener('submit', function () { f.value = step + ':' + only + '|' + Date.now(); }, true);
      if (submit) submit.addEventListener('click', function () { f.value = step + ':' + only + '|' + Date.now(); }, true);
    } else {
      if (submit) submit.style.display = 'none';
      outcomes.forEach(function (b) {
        b.addEventListener('click', function () {
          f.value = step + ':' + b.getAttribute('data-outcome') + '|' + Date.now();
          if (submit) submit.click(); else if (f.form) f.form.submit();
        });
      });
    }
  }
  ready();
})();
</script>
""";
        return common + $$$"""
<script>
(function () {
  var params = new URLSearchParams(location.search);
  var id = (params.get('id') || '').replace(/[{}]/g, '');
  var err = document.getElementById('vsd-step-error');
  document.querySelectorAll('#vsd-step-actions .vsd-outcome').forEach(function (b) {
    b.addEventListener('click', function () {
      if (!/^[0-9a-fA-F-]{36}$/.test(id)) { err.textContent = 'Missing request id.'; return; }
      b.disabled = true;
      var body = {};
      body['{{{column}}}'] = '{{{stepId}}}:' + b.getAttribute('data-outcome') + '|' + Date.now();
      vsdApi('PATCH', '/_api/{{{d.EntitySet}}}(' + id + ')', body)
        .then(function () { location.href = '{{{d.DetailsPage}}}?id=' + id; })
        .catch(function (e) { err.textContent = e.message; b.disabled = false; });
    });
  });
})();
</script>
""";
    }
}
