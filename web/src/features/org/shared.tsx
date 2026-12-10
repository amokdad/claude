import { Avatar, Badge, makeStyles, tokens, Tooltip } from '@fluentui/react-components';
import type { BindingMode, User } from '@/generated/serviceDefinition';
import type { Lang } from '@/shared/i18n';
import { isOutOfOffice } from './orgModel';

export const useOrgStyles = makeStyles({
  card: { flexShrink: 0 },
  fill: { minWidth: 0, width: '100%', maxWidth: '100%' },
  row: { display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: tokens.spacingHorizontalS },
  avatars: { display: 'flex', flexWrap: 'wrap', gap: tokens.spacingHorizontalXS },
  muted: { color: tokens.colorNeutralForeground3 },
  warn: { color: tokens.colorPaletteDarkOrangeForeground1 },
  load: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS },
  bar: { height: '6px', borderRadius: '3px', background: tokens.colorBrandBackground },
  barHigh: { background: tokens.colorPaletteDarkOrangeBackground3 },
  form: { display: 'flex', flexWrap: 'wrap', alignItems: 'end', gap: tokens.spacingHorizontalS, marginBlockStart: tokens.spacingVerticalM },
});

export function ModeBadge({ mode, lang, missing }: { mode?: BindingMode; lang: Lang; missing?: boolean }) {
  const ar = lang === 'ar';
  if (missing)
    return (
      <Badge appearance="tint" color="danger">
        {ar ? 'غير موجود' : 'Bound · not found'}
      </Badge>
    );
  return mode === 'bound' ? (
    <Badge appearance="tint" color="informative">
      {ar ? 'مرتبط' : 'Bound'}
    </Badge>
  ) : (
    <Badge appearance="tint" color="brand">
      {ar ? 'مملوك' : 'Owned'}
    </Badge>
  );
}

export function UserChip({ user, lang }: { user: User; lang: Lang }) {
  const off = isOutOfOffice(user);
  return (
    <Tooltip content={off ? (lang === 'ar' ? `${user.name} · خارج المكتب` : `${user.name} · out of office`) : user.name} relationship="label">
      <Avatar size={24} name={user.name} badge={off ? { status: 'out-of-office' } : undefined} />
    </Tooltip>
  );
}
