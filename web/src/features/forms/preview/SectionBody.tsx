import { makeStyles, mergeClasses } from '@fluentui/react-components';
import type { FormSection, LocalizedText, ServiceDefinition } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { isReadOnly, isRequired, isVisible, type Values } from '../evaluate';
import { FieldControl } from './FieldControl';

const useStyles = makeStyles({
  grid: { display: 'grid', gap: '12px 20px' },
  cell: { display: 'flex', flexDirection: 'column', gap: '4px', padding: '4px', borderRadius: '4px', minWidth: 0 },
  selected: { outline: '2px dashed #8764b8', outlineOffset: '2px' },
  label: { fontSize: '14px', fontWeight: 600, color: '#222' },
  req: { color: '#c50f1f', marginInlineStart: '2px' },
  help: { fontSize: '12px', color: '#666' },
  error: { fontSize: '12px', color: '#c50f1f' },
});

export interface SectionBodyProps {
  definition: ServiceDefinition;
  section: FormSection;
  values: Values;
  errors: Record<string, LocalizedText>;
  lang: Lang;
  selectedFieldId?: string;
  /** Inline the section into one column on narrow previews. */
  columns?: number;
  onChange: (fieldId: string, v: unknown) => void;
  onSelectField?: (id: string) => void;
}

/** Renders a section's visible fields in its column grid; shared by both previews. */
export function SectionBody({ definition, section, values, errors, lang, selectedFieldId, columns, onChange, onSelectField }: SectionBodyProps) {
  const s = useStyles();
  const cols = columns ?? section.columns ?? 2;
  return (
    <div className={s.grid} style={{ gridTemplateColumns: `repeat(${cols}, minmax(0, 1fr))` }}>
      {section.fields
        .filter((f) => isVisible(f, values))
        .map((f) => {
          const err = errors[f.id];
          const full = f.type === 'repeater' || f.type === 'readOnlyInfo' || f.type === 'file' || f.type === 'address';
          const span = Math.min(cols, full ? cols : (f.width ?? 1));
          return (
            <div
              key={f.id}
              className={mergeClasses(s.cell, f.id === selectedFieldId && s.selected)}
              style={{ gridColumn: `span ${span}` }}
              data-preview-field={f.id}
              onClickCapture={() => onSelectField?.(f.id)}
            >
              <label className={s.label} htmlFor={`pv-${f.id}`} id={`pv-${f.id}-label`}>
                {t(f.label, lang)}
                {isRequired(f, values) && !isReadOnly(f, values) && (
                  <span className={s.req} aria-hidden>
                    *
                  </span>
                )}
              </label>
              <FieldControl
                definition={definition}
                field={f}
                value={values[f.id]}
                values={values}
                lang={lang}
                readOnly={isReadOnly(f, values)}
                invalid={!!err}
                onChange={(v) => onChange(f.id, v)}
              />
              {f.help && <span className={s.help}>{t(f.help, lang)}</span>}
              {err && (
                <span className={s.error} role="alert">
                  {t(err, lang)}
                </span>
              )}
            </div>
          );
        })}
    </div>
  );
}
