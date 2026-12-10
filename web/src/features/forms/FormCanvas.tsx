import { useState, type CSSProperties, type PointerEventHandler, type ReactNode } from 'react';
import {
  DndContext,
  DragOverlay,
  KeyboardSensor,
  PointerSensor,
  closestCorners,
  useDraggable,
  useDroppable,
  useSensor,
  useSensors,
  type DragEndEvent,
  type DragStartEvent,
} from '@dnd-kit/core';
import { SortableContext, sortableKeyboardCoordinates, useSortable, verticalListSortingStrategy } from '@dnd-kit/sortable';
import { Badge, Button, Checkbox, makeStyles, mergeClasses, Text, tokens, Tooltip } from '@fluentui/react-components';
import { AddRegular, ReOrderDotsVerticalRegular, EyeTrackingRegular } from '@fluentui/react-icons';
import type { Field, FieldType, Form } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { PALETTE, findField, paletteItem, type ExistingField } from './model';
import { describeCondition } from './evaluate';

/** What the canvas emits; the page turns these into definition updates. */
export type CanvasCommand =
  | { kind: 'addField'; type: FieldType; sectionId: string; index: number }
  | { kind: 'moveField'; fieldId: string; sectionId: string; index: number }
  | { kind: 'moveSection'; from: number; to: number }
  | { kind: 'addExisting'; key: string; readOnly: boolean; sectionId: string; index: number };

const useStyles = makeStyles({
  root: { display: 'grid', gridTemplateColumns: '150px 1fr', gap: tokens.spacingHorizontalM, minHeight: 0 },
  palette: { display: 'flex', flexDirection: 'column', gap: '2px' },
  existingHead: { marginBlockStart: tokens.spacingVerticalM },
  paletteItem: {
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalXS,
    padding: `${tokens.spacingVerticalXXS} ${tokens.spacingHorizontalS}`,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
    background: tokens.colorNeutralBackground1,
    cursor: 'grab',
    fontSize: tokens.fontSizeBase200,
    textAlign: 'start',
    touchAction: 'none',
    ':hover': { background: tokens.colorNeutralBackground1Hover },
  },
  sections: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalS },
  section: {
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusLarge,
    background: tokens.colorNeutralBackground2,
    padding: tokens.spacingVerticalS,
  },
  sectionSelected: { outline: `2px solid ${tokens.colorBrandStroke1}` },
  sectionHead: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalXS, marginBlockEnd: tokens.spacingVerticalXS },
  drop: { display: 'flex', flexDirection: 'column', gap: '4px', minHeight: '36px', borderRadius: tokens.borderRadiusMedium },
  dropOver: { background: tokens.colorBrandBackground2 },
  empty: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, padding: tokens.spacingVerticalS, textAlign: 'center' },
  field: {
    display: 'flex',
    alignItems: 'center',
    gap: tokens.spacingHorizontalS,
    padding: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalS}`,
    background: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
    cursor: 'pointer',
  },
  fieldSelected: { border: `1px solid ${tokens.colorBrandStroke1}`, background: tokens.colorBrandBackground2 },
  handle: { cursor: 'grab', color: tokens.colorNeutralForeground3, display: 'flex', touchAction: 'none', background: 'none', border: 'none', padding: 0 },
  fieldText: { display: 'flex', flexDirection: 'column', flex: 1, minWidth: 0 },
  meta: { fontSize: tokens.fontSizeBase100, color: tokens.colorNeutralForeground3 },
  cond: { fontSize: tokens.fontSizeBase100, color: tokens.colorPaletteMarigoldForeground2 },
  overlay: { padding: tokens.spacingVerticalXS, background: tokens.colorNeutralBackground1, boxShadow: tokens.shadow16, borderRadius: tokens.borderRadiusMedium },
});

const transformStyle = (transform: { x: number; y: number } | null, transition?: string): CSSProperties => ({
  transform: transform ? `translate3d(${transform.x}px, ${transform.y}px, 0)` : undefined,
  transition,
});

function PaletteButton({ type, lang, onAdd }: { type: FieldType; lang: Lang; onAdd: () => void }) {
  const s = useStyles();
  const { attributes, listeners, setNodeRef } = useDraggable({ id: `palette:${type}` });
  return (
    <button
      ref={setNodeRef}
      className={s.paletteItem}
      {...attributes}
      onPointerDown={listeners?.onPointerDown as PointerEventHandler<HTMLButtonElement> | undefined}
      onClick={onAdd}
      aria-label={`Add ${paletteItem(type).label.en}`}>
      <AddRegular fontSize={12} />
      {t(paletteItem(type).label, lang)}
    </button>
  );
}

function FieldCard({ field, lang, selected, onSelect }: { field: Field; lang: Lang; selected: boolean; onSelect: () => void }) {
  const s = useStyles();
  const { attributes, listeners, setNodeRef, setActivatorNodeRef, transform, transition, isDragging } = useSortable({ id: `field:${field.id}` });
  const mode = field.binding?.mode ?? 'unbound';
  const required = field.required || field.requiredWhen;
  return (
    <div
      ref={setNodeRef}
      style={{ ...transformStyle(transform, transition), opacity: isDragging ? 0.4 : 1 }}
      className={mergeClasses(s.field, selected && s.fieldSelected)}
      onClick={onSelect}
      data-testid={`field-${field.id}`}
      aria-selected={selected}
      role="option"
    >
      <button ref={setActivatorNodeRef} className={s.handle} {...attributes} {...listeners} aria-label={`Move ${field.label.en}`}>
        <ReOrderDotsVerticalRegular />
      </button>
      <span className={s.fieldText}>
        <Text size={300} truncate wrap={false}>
          {t(field.label, lang)}
          {required ? ' *' : ''}
        </Text>
        <span className={s.meta}>
          {t(paletteItem(field.type).label, lang)}
          {field.binding?.column ? ` · ${field.binding.table ? `${field.binding.table}.` : ''}${field.binding.column}` : ''}
        </span>
        {field.visibleWhen && (
          <span className={s.cond}>
            <EyeTrackingRegular fontSize={10} /> {describeCondition(field.visibleWhen)}
          </span>
        )}
      </span>
      <Badge size="small" appearance="tint" color={mode === 'bound' ? 'brand' : mode === 'owned' ? 'success' : 'subtle'}>
        {mode === 'bound' ? 'Bound' : mode === 'owned' ? 'Owned' : 'Form only'}
      </Badge>
    </div>
  );
}

function SectionCard(props: {
  section: Form['sections'][number];
  lang: Lang;
  selected: boolean;
  selectedFieldId?: string;
  onSelect: () => void;
  onSelectField: (id: string) => void;
  children?: ReactNode;
}) {
  const { section, lang, selected, selectedFieldId, onSelect, onSelectField } = props;
  const s = useStyles();
  const { attributes, listeners, setNodeRef, setActivatorNodeRef, transform, transition } = useSortable({ id: `section:${section.id}` });
  const { setNodeRef: setDropRef, isOver } = useDroppable({ id: `drop:${section.id}` });
  return (
    <section
      ref={setNodeRef}
      style={transformStyle(transform, transition)}
      className={mergeClasses(s.section, selected && s.sectionSelected)}
      aria-label={`Section ${section.label.en}`}
    >
      <div className={s.sectionHead} onClick={onSelect}>
        <button ref={setActivatorNodeRef} className={s.handle} {...attributes} {...listeners} aria-label={`Move section ${section.label.en}`}>
          <ReOrderDotsVerticalRegular />
        </button>
        <Text weight="semibold">{t(section.label, lang)}</Text>
        <Text className={s.meta}>
          {section.columns ?? 2} col · {section.fields.length} fields
        </Text>
        {section.visibleWhen && <span className={s.cond}>◆ {describeCondition(section.visibleWhen)}</span>}
      </div>
      <SortableContext items={section.fields.map((f) => `field:${f.id}`)} strategy={verticalListSortingStrategy}>
        <div ref={setDropRef} className={mergeClasses(s.drop, isOver && s.dropOver)} role="listbox" aria-label={`${section.label.en} fields`}>
          {section.fields.map((f) => (
            <FieldCard key={f.id} field={f} lang={lang} selected={f.id === selectedFieldId} onSelect={() => onSelectField(f.id)} />
          ))}
          {section.fields.length === 0 && <div className={s.empty}>Drag a field type here</div>}
        </div>
      </SortableContext>
    </section>
  );
}

export interface FormCanvasProps {
  form: Form;
  lang: Lang;
  selectedFieldId?: string;
  selectedSectionId?: string;
  onSelectField: (id: string) => void;
  onSelectSection: (id: string) => void;
  onAddSection: () => void;
  onCommand: (cmd: CanvasCommand) => void;
  /** Stored fields from the service's other forms that can be added here. */
  existing?: ExistingField[];
}

/** Resolves a drop target id to a section and insertion index. */
export function resolveDrop(form: Form, overId: string): { sectionId: string; index: number } | undefined {
  if (overId.startsWith('field:')) {
    const hit = findField(form, overId.slice(6));
    return hit && { sectionId: hit.section.id, index: hit.index };
  }
  const sectionId = overId.startsWith('drop:') ? overId.slice(5) : overId.startsWith('section:') ? overId.slice(8) : undefined;
  const section = form.sections.find((x) => x.id === sectionId);
  return section && { sectionId: section.id, index: section.fields.length };
}

/** Maps a finished drag to a canvas command (exported for tests). */
export function dragToCommand(form: Form, activeId: string, overId: string | undefined): CanvasCommand | undefined {
  if (!overId || activeId === overId) return undefined;
  if (activeId.startsWith('section:')) {
    const from = form.sections.findIndex((x) => `section:${x.id}` === activeId);
    const target = resolveDrop(form, overId);
    const to = form.sections.findIndex((x) => x.id === target?.sectionId);
    return from >= 0 && to >= 0 && from !== to ? { kind: 'moveSection', from, to } : undefined;
  }
  const target = resolveDrop(form, overId);
  if (!target) return undefined;
  if (activeId.startsWith('palette:')) return { kind: 'addField', type: activeId.slice(8) as FieldType, ...target };
  if (activeId.startsWith('field:')) return { kind: 'moveField', fieldId: activeId.slice(6), ...target };
  return undefined;
}

export function FormCanvas({ form, lang, selectedFieldId, selectedSectionId, onSelectField, onSelectSection, onAddSection, onCommand, existing = [] }: FormCanvasProps) {
  const s = useStyles();
  const [active, setActive] = useState<string>();
  // Back-office forms usually show what the applicant entered without letting staff change it.
  const [asReadOnly, setAsReadOnly] = useState(form.channel === 'backoffice');
  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: 5 } }),
    useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }),
  );
  const targetSection = selectedSectionId ?? form.sections[0]?.id;

  const onDragStart = (e: DragStartEvent) => setActive(String(e.active.id));
  const onDragEnd = (e: DragEndEvent) => {
    setActive(undefined);
    const cmd = dragToCommand(form, String(e.active.id), e.over ? String(e.over.id) : undefined);
    if (cmd) onCommand(cmd);
  };

  const overlayLabel = active?.startsWith('palette:')
    ? t(paletteItem(active.slice(8) as FieldType).label, lang)
    : active?.startsWith('field:')
      ? t(findField(form, active.slice(6))?.field.label, lang)
      : active?.startsWith('section:')
        ? t(form.sections.find((x) => `section:${x.id}` === active)?.label, lang)
        : undefined;

  return (
    <DndContext sensors={sensors} collisionDetection={closestCorners} onDragStart={onDragStart} onDragEnd={onDragEnd} onDragCancel={() => setActive(undefined)}>
      <div className={s.root}>
        <div className={s.palette} aria-label="Field types">
          <Text size={200} weight="semibold">
            {lang === 'ar' ? 'أنواع الحقول' : 'Field types'}
          </Text>
          {PALETTE.map((p) => (
            <PaletteButton
              key={p.type}
              type={p.type}
              lang={lang}
              onAdd={() => {
                const sec = form.sections.find((x) => x.id === targetSection);
                if (sec) onCommand({ kind: 'addField', type: p.type, sectionId: sec.id, index: sec.fields.length });
              }}
            />
          ))}
          {existing.length > 0 && (
            <div className={s.palette} role="group" aria-label="Fields from other forms">
              <Text size={200} weight="semibold" className={s.existingHead}>
                {lang === 'ar' ? 'حقول من نماذج أخرى' : 'From other forms'}
              </Text>
              <Checkbox
                size="medium"
                label={lang === 'ar' ? 'للقراءة فقط' : 'Add as read-only'}
                checked={asReadOnly}
                onChange={(_, d) => setAsReadOnly(!!d.checked)}
              />
              {existing.map((x) => (
                <Tooltip key={x.key} content={`${t(x.sourceForm.name, lang)} · ${x.field.binding?.column ?? ''}`} relationship="description">
                  <Button
                    className={s.paletteItem}
                    appearance="subtle"
                    icon={<AddRegular />}
                    aria-label={`Add existing ${t(x.field.label, 'en')}`}
                    onClick={() => {
                      const sec = form.sections.find((y) => y.id === targetSection);
                      if (sec) onCommand({ kind: 'addExisting', key: x.key, readOnly: asReadOnly, sectionId: sec.id, index: sec.fields.length });
                    }}
                  >
                    {t(x.field.label, lang)}
                  </Button>
                </Tooltip>
              ))}
            </div>
          )}
        </div>
        <div className={s.sections}>
          <SortableContext items={form.sections.map((x) => `section:${x.id}`)} strategy={verticalListSortingStrategy}>
            {form.sections.map((section) => (
              <SectionCard
                key={section.id}
                section={section}
                lang={lang}
                selected={section.id === selectedSectionId && !selectedFieldId}
                selectedFieldId={selectedFieldId}
                onSelect={() => onSelectSection(section.id)}
                onSelectField={onSelectField}
              />
            ))}
          </SortableContext>
          <Tooltip content="Add a section (a wizard page on the portal, a form section in Dynamics)" relationship="description">
            <Button icon={<AddRegular />} appearance="subtle" onClick={onAddSection}>
              {lang === 'ar' ? 'إضافة قسم' : 'Add section'}
            </Button>
          </Tooltip>
        </div>
      </div>
      <DragOverlay>{overlayLabel ? <div className={s.overlay}>{overlayLabel}</div> : null}</DragOverlay>
    </DndContext>
  );
}
