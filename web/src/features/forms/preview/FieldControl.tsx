import { makeStyles, mergeClasses, tokens } from '@fluentui/react-components';
import type { Field, LocalizedText, ServiceDefinition } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import type { FileValue, Values } from '../evaluate';

/**
 * Plain HTML controls for the previews. They intentionally do not use Fluent inputs: the portal
 * renders Bootstrap-styled Power Pages controls and the model-driven preview its own look.
 */

export const TX = {
  en: { yes: 'Yes', no: 'No', select: 'Select…', drop: 'Drop files here or browse', addRow: 'Add row', sign: 'Sign here', prefilled: 'Prefilled', lookup: 'Search…' },
  ar: { yes: 'نعم', no: 'لا', select: 'اختر…', drop: 'اسحب الملفات هنا أو تصفح', addRow: 'إضافة صف', sign: 'وقّع هنا', prefilled: 'معبأ مسبقًا', lookup: 'بحث…' },
};

const useStyles = makeStyles({
  input: {
    width: '100%',
    boxSizing: 'border-box',
    padding: '6px 10px',
    border: '1px solid #b9b9b9',
    borderRadius: '4px',
    fontSize: '14px',
    fontFamily: 'inherit',
    background: '#fff',
    color: '#222',
    ':focus': { outline: '2px solid #1a5fb4', outlineOffset: '0' },
  },
  invalid: { borderTopColor: '#c50f1f', borderBottomColor: '#c50f1f', borderLeftColor: '#c50f1f', borderRightColor: '#c50f1f' },
  readOnly: { background: '#f3f3f3', color: '#444' },
  yn: { display: 'flex', gap: '16px' },
  drop: {
    display: 'flex',
    flexDirection: 'column',
    gap: '4px',
    padding: '12px',
    border: '1px dashed #8a8a8a',
    borderRadius: '6px',
    background: '#fafafa',
    fontSize: '13px',
    cursor: 'pointer',
  },
  hiddenFile: { position: 'absolute', width: '1px', height: '1px', opacity: 0 },
  table: { width: '100%', borderCollapse: 'collapse', fontSize: '13px', '& td, & th': { border: '1px solid #ddd', padding: '4px', textAlign: 'start' } },
  signature: { height: '60px', border: '1px dashed #8a8a8a', borderRadius: '6px', display: 'flex', alignItems: 'center', justifyContent: 'center', color: '#777' },
  info: { padding: '8px 10px', background: tokens.colorNeutralBackground3, borderRadius: '4px', fontSize: '13px' },
  link: { background: 'none', border: 'none', color: '#1a5fb4', cursor: 'pointer', padding: 0, fontSize: '13px' },
});

export interface ControlProps {
  definition: ServiceDefinition;
  field: Field;
  value: unknown;
  values: Values;
  lang: Lang;
  readOnly: boolean;
  invalid: boolean;
  onChange: (v: unknown) => void;
}

function optionsFor(def: ServiceDefinition, f: Field): { value: string | number; label: LocalizedText }[] {
  if (f.optionSetRef) return def.data?.choices?.find((c) => c.name === f.optionSetRef)?.options ?? [];
  return f.options ?? [];
}

/** Sample rows for lookups so the preview is clickable without Dataverse. */
function lookupSamples(f: Field): string[] {
  const table = f.lookup?.table ?? f.binding?.table ?? 'record';
  return [1, 2, 3].map((i) => `${table} #${i}`);
}

export function placeholderFor(f: Field): string {
  const b = f.binding;
  return b?.path ?? (b?.column ? `${b.table ? `${b.table}.` : ''}${b.column}` : f.id);
}

export function FieldControl({ definition, field: f, value, lang, readOnly, invalid, onChange }: ControlProps) {
  const s = useStyles();
  const L = TX[lang];
  const id = `pv-${f.id}`;
  const cls = mergeClasses(s.input, invalid && s.invalid, readOnly && s.readOnly);
  const common = { id, 'aria-invalid': invalid || undefined, 'aria-readonly': readOnly || undefined };
  const str = value == null ? '' : String(value);

  switch (f.type) {
    case 'readOnlyInfo':
      return <div className={s.info}>{str || `‹${placeholderFor(f)}›`}</div>;
    case 'multiline':
    case 'address':
      return <textarea {...common} className={cls} rows={3} readOnly={readOnly} value={str} placeholder={t(f.placeholder, lang)} onChange={(e) => onChange(e.target.value)} />;
    case 'boolean':
      return (
        <div className={s.yn} role="radiogroup" aria-labelledby={`${id}-label`}>
          {[true, false].map((b) => (
            <label key={String(b)}>
              <input type="radio" name={id} disabled={readOnly} checked={value === b} onChange={() => onChange(b)} /> {b ? L.yes : L.no}
            </label>
          ))}
        </div>
      );
    case 'choice':
      return (
        <select {...common} className={cls} disabled={readOnly} value={str} onChange={(e) => onChange(e.target.value === '' ? undefined : e.target.value)}>
          <option value="">{L.select}</option>
          {optionsFor(definition, f).map((o) => (
            <option key={o.value} value={String(o.value)}>
              {t(o.label, lang)}
            </option>
          ))}
        </select>
      );
    case 'multiChoice': {
      const arr = Array.isArray(value) ? (value as string[]) : [];
      return (
        <div className={s.yn} role="group" style={{ flexWrap: 'wrap' }}>
          {optionsFor(definition, f).map((o) => (
            <label key={o.value}>
              <input
                type="checkbox"
                disabled={readOnly}
                checked={arr.includes(String(o.value))}
                onChange={(e) => onChange(e.target.checked ? [...arr, String(o.value)] : arr.filter((x) => x !== String(o.value)))}
              />{' '}
              {t(o.label, lang)}
            </label>
          ))}
        </div>
      );
    }
    case 'lookup':
      return (
        <select {...common} className={cls} disabled={readOnly} value={str} onChange={(e) => onChange(e.target.value || undefined)}>
          <option value="">{readOnly ? `‹${placeholderFor(f)}›` : L.lookup}</option>
          {lookupSamples(f).map((x) => (
            <option key={x}>{x}</option>
          ))}
        </select>
      );
    case 'file': {
      const files = Array.isArray(value) ? (value as FileValue[]) : [];
      return (
        <label className={mergeClasses(s.drop, invalid && s.invalid)}>
          <input
            {...common}
            className={s.hiddenFile}
            type="file"
            disabled={readOnly}
            multiple={(f.file?.maxFiles ?? 1) > 1}
            accept={f.file?.accept?.join(',')}
            onChange={(e) => onChange(Array.from(e.target.files ?? []).map((file) => ({ name: file.name, sizeMb: file.size / 1024 / 1024 })))}
          />
          <span>📎 {files.length ? files.map((x) => x.name).join(', ') : L.drop}</span>
          <span style={{ color: '#666', fontSize: '12px' }}>
            {[f.file?.accept?.join(' '), f.file?.maxSizeMb && `≤ ${f.file.maxSizeMb} MB`, f.file?.maxFiles && f.file.maxFiles > 1 && `× ${f.file.maxFiles}`].filter(Boolean).join(' · ')}
          </span>
        </label>
      );
    }
    case 'signature':
      return <div className={s.signature}>✍ {L.sign}</div>;
    case 'repeater': {
      const rows = Array.isArray(value) ? (value as Values[]) : [];
      const cols = f.repeater?.fields ?? [];
      return (
        <div>
          <table className={s.table}>
            <thead>
              <tr>
                {cols.map((c) => (
                  <th key={c.id}>{t(c.label, lang)}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((r, i) => (
                <tr key={i}>
                  {cols.map((c) => (
                    <td key={c.id}>
                      <input className={s.input} aria-label={`${t(c.label, lang)} ${i + 1}`} value={String(r[c.id] ?? '')} readOnly={readOnly} onChange={(e) => onChange(rows.map((x, j) => (j === i ? { ...x, [c.id]: e.target.value } : x)))} />
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
          {!readOnly && (!f.repeater?.maxItems || rows.length < f.repeater.maxItems) && (
            <button type="button" className={s.link} onClick={() => onChange([...rows, {}])}>
              + {L.addRow}
            </button>
          )}
        </div>
      );
    }
    default: {
      const type = { number: 'number', decimal: 'number', currency: 'number', date: 'date', datetime: 'datetime-local', email: 'email', phone: 'tel', url: 'url' }[f.type as string] ?? 'text';
      return (
        <input
          {...common}
          className={cls}
          type={type}
          dir={f.type === 'phone' || f.type === 'email' || f.type === 'url' ? 'ltr' : undefined}
          readOnly={readOnly}
          value={str}
          placeholder={readOnly ? `‹${placeholderFor(f)}›` : t(f.placeholder, lang)}
          onChange={(e) => onChange(e.target.value === '' ? undefined : type === 'number' ? Number(e.target.value) : e.target.value)}
        />
      );
    }
  }
}
