namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// The action panel on the back-office work item form (an HTML web resource). It reads the work item the form shows and
/// offers what the workflow engine wrote to vsd_actions: Claim, Approve / Reject / Return for approvals, or one button
/// per outcome of a task step, with a comment (required to reject or return). Acting writes vsd_claim, vsd_decision or
/// vsd_outcome + vsd_comment; the WorkItemPlugin moves the case on, and any error it raises is shown here. Also links
/// to the request record. English or Arabic (right-to-left) from the user's Dataverse language.
/// </summary>
public static class WorkItemInbox
{
    public const string Html = """
<!DOCTYPE html>
<html>
<head>
<meta charset="utf-8" />
<title>Work item actions</title>
<style>
  body { font-family: "Segoe UI", "Segoe UI Web (West European)", -apple-system, sans-serif; font-size: 14px; margin: 0; padding: 8px 4px; color: #242424; }
  .muted { color: #616161; }
  .row { display: flex; gap: 8px; flex-wrap: wrap; margin-block: 8px; }
  button { font: inherit; border-radius: 4px; padding: 6px 14px; border: 1px solid #d1d1d1; background: #fff; cursor: pointer; }
  button.primary { background: #0f6cbd; border-color: #0f6cbd; color: #fff; }
  button.danger { background: #fff; border-color: #c50f1f; color: #c50f1f; }
  button:disabled { opacity: .5; cursor: default; }
  textarea { box-sizing: border-box; inline-size: 100%; font: inherit; padding: 6px; border: 1px solid #d1d1d1; border-radius: 4px; }
  .error { color: #c50f1f; }
  .ok { color: #107c10; }
  a { color: #0f6cbd; cursor: pointer; }
</style>
</head>
<body>
<div id="panel"><span class="muted">…</span></div>
<script>
(function () {
  var X = (window.parent && window.parent.Xrm) || window.Xrm;
  var lang = 1033;
  try { lang = X.Utility.getGlobalContext().userSettings.languageId; } catch (e) { }
  var ar = lang === 1025;
  if (ar) document.documentElement.dir = 'rtl';
  function t(en, a) { return ar ? a : en; }
  function el(tag, attrs, text) { var e = document.createElement(tag); for (var k in attrs || {}) e.setAttribute(k, attrs[k]); if (text != null) e.textContent = text; return e; }
  var panel = document.getElementById('panel');

  function recordId() {
    var q = new URLSearchParams(location.search);
    var id = q.get('id');
    if (!id) { try { id = window.parent.Xrm.Page.data.entity.getId(); } catch (e) { } }
    return (id || '').replace(/[{}]/g, '');
  }
  function api(method, path, body) {
    var base = (X && X.Utility ? X.Utility.getGlobalContext().getClientUrl() : '') + '/api/data/v9.2/';
    return fetch(base + path, {
      method: method, credentials: 'same-origin',
      headers: { 'Accept': 'application/json', 'Content-Type': 'application/json', 'OData-Version': '4.0', 'OData-MaxVersion': '4.0' },
      body: body ? JSON.stringify(body) : undefined
    }).then(function (r) {
      if (r.ok) return r.status === 204 ? null : r.json();
      return r.json().then(function (j) { throw new Error((j.error && j.error.message) || ('HTTP ' + r.status)); }, function () { throw new Error('HTTP ' + r.status); });
    });
  }
  function refreshForm() { try { window.parent.Xrm.Page.data.refresh(false); } catch (e) { } }

  function render(w) {
    panel.innerHTML = '';
    var actions = [];
    try { actions = JSON.parse(w.vsd_actions || '[]'); } catch (e) { }
    if (w.vsd_regardingtable && w.vsd_regardingid) {
      var link = el('a', { role: 'link', tabindex: '0' }, t('Open request', 'فتح الطلب') + (w.vsd_casenumber ? ' ' + w.vsd_casenumber : ''));
      link.onclick = function () { X.Navigation.openForm({ entityName: w.vsd_regardingtable, entityId: w.vsd_regardingid }); };
      var p = el('p'); p.appendChild(link); panel.appendChild(p);
    }
    if (w.vsd_state !== 'open') {
      panel.appendChild(el('p', { 'class': 'ok' }, t('This work item is done', 'تم إنجاز هذه المهمة') + (w.vsd_outcome ? ' (' + w.vsd_outcome + ')' : '') + '.'));
      return;
    }
    if (!actions.length) { panel.appendChild(el('p', { 'class': 'muted' }, t('Nothing to do here: the case moves on by itself.', 'لا يوجد إجراء هنا: يتابع الطلب تلقائياً.'))); return; }
    var claim = actions.filter(function (a) { return a.type === 'claim'; })[0];
    var rest = actions.filter(function (a) { return a.type !== 'claim'; });
    var label = el('label', { 'for': 'vsd-comment' }, t('Comment', 'تعليق'));
    var comment = el('textarea', { id: 'vsd-comment', rows: '3' });
    var error = el('p', { 'class': 'error', role: 'alert' });
    var row = el('div', { 'class': 'row' });
    function act(a, button) {
      var text = comment.value.trim();
      if ((a.id === 'reject' || a.id === 'return') && !text) { error.textContent = t('Add a comment to explain this decision.', 'أضف تعليقاً يوضح هذا القرار.'); comment.focus(); return; }
      var body = a.type === 'claim' ? { vsd_claim: true } : a.type === 'decision' ? { vsd_decision: a.id, vsd_comment: text } : { vsd_outcome: a.id, vsd_comment: text };
      error.textContent = '';
      Array.prototype.forEach.call(panel.querySelectorAll('button'), function (b) { b.disabled = true; });
      api('PATCH', 'vsd_workitems(' + recordId() + ')', body)
        .then(function () { refreshForm(); load(); })
        .catch(function (e) { error.textContent = e.message; Array.prototype.forEach.call(panel.querySelectorAll('button'), function (b) { b.disabled = false; }); });
    }
    if (claim) {
      var cb = el('button', { type: 'button', 'class': 'primary' }, ar ? claim.ar : claim.en);
      cb.onclick = function () { act(claim, cb); };
      var cr = el('div', { 'class': 'row' }); cr.appendChild(cb);
      panel.appendChild(el('p', { 'class': 'muted' }, t('This item waits in a team queue. Claim it to work on it.', 'هذه المهمة في قائمة انتظار الفريق. استلمها للعمل عليها.')));
      panel.appendChild(cr);
    }
    rest.forEach(function (a, i) {
      var b = el('button', { type: 'button', 'class': a.id === 'reject' ? 'danger' : i === 0 ? 'primary' : '' }, ar ? (a.ar || a.en) : a.en);
      b.onclick = function () { act(a, b); };
      row.appendChild(b);
    });
    panel.appendChild(label); panel.appendChild(comment); panel.appendChild(row); panel.appendChild(error);
  }

  function load() {
    var id = recordId();
    if (!id) { panel.innerHTML = ''; panel.appendChild(el('p', { 'class': 'muted' }, t('Save the work item first.', 'احفظ المهمة أولاً.'))); return; }
    api('GET', 'vsd_workitems(' + id + ')?$select=vsd_actions,vsd_state,vsd_kind,vsd_outcome,vsd_regardingtable,vsd_regardingid,vsd_casenumber')
      .then(render)
      .catch(function (e) { panel.innerHTML = ''; panel.appendChild(el('p', { 'class': 'error' }, e.message)); });
  }
  load();
})();
</script>
</body>
</html>
""";
}
