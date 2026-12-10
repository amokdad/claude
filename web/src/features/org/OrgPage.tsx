import { useMemo, useState } from 'react';
import { Badge, makeStyles, MessageBar, MessageBarBody, Tab, TabList, Text, tokens } from '@fluentui/react-components';
import { ShieldCheckmarkRegular } from '@fluentui/react-icons';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { EnvironmentBar } from '../data/EnvironmentBar';
import { DriftCard } from '../data/DriftCard';
import { dataverseStore, useDataverse } from '../data/useDataverse';
import { validateOrg } from './orgModel';
import { TeamsPanel } from './TeamsPanel';
import { UsersPanel } from './UsersPanel';
import { RolesPanel } from './RolesPanel';
import { BusinessUnitsPanel } from './BusinessUnitsPanel';

type OrgTab = 'teams' | 'users' | 'roles' | 'bus';
const TABS: { id: OrgTab; en: string; ar: string }[] = [
  { id: 'teams', en: 'Teams', ar: 'الفرق' },
  { id: 'users', en: 'Users', ar: 'المستخدمون' },
  { id: 'roles', en: 'Roles', ar: 'الأدوار' },
  { id: 'bus', en: 'Business units', ar: 'وحدات العمل' },
];

const useStyles = makeStyles({
  fixed: { flexShrink: 0 },
  list: { margin: 0, paddingInlineStart: tokens.spacingHorizontalL },
});

/** Teams, users, roles and business units, mapped to Dataverse and Power Pages. Owned by the Org & Data workstream. */
export function OrgPage() {
  const s = useStyles();
  const { definition, lang } = useDefinition();
  const dv = useDataverse();
  const ar = lang === 'ar';
  const [tab, setTab] = useState<OrgTab>('teams');
  const org = definition.org ?? {};
  const issues = useMemo(() => validateOrg(definition), [definition]);
  const errors = issues.filter((i) => i.severity === 'error');

  return (
    <>
      <PageHeader
        title={ar ? 'الهيكل التنظيمي' : 'Organization'}
        subtitle={`${org.teams?.length ?? 0} ${ar ? 'فرق' : 'teams'} · ${org.users?.length ?? 0} ${ar ? 'مستخدمين' : 'users'} · ${org.roles?.length ?? 0} ${ar ? 'أدوار' : 'roles'}`}
      />
      <EnvironmentBar dv={dv} lang={lang}>
        <Text size={200}>
          {ar ? 'الكائنات الموجودة ' : 'Existing Dataverse objects are '}
          <Badge appearance="tint" color="informative">{ar ? 'مرتبطة' : 'Bound'}</Badge>
          {ar ? '، والجديدة ' : '. New ones are '}
          <Badge appearance="tint" color="brand">{ar ? 'مملوكة' : 'Owned'}</Badge>
          {ar ? ' وتُنشأ عند النشر.' : ' and created on deploy.'}
        </Text>
      </EnvironmentBar>

      {issues.length > 0 && (
        <MessageBar intent={errors.length ? 'error' : 'warning'}>
          <MessageBarBody>
            <Text weight="semibold">
              {errors.length ? `${errors.length} ${ar ? 'أخطاء' : 'errors'}` : `${issues.length} ${ar ? 'تحذيرات' : 'warnings'}`}
            </Text>
            <ul className={s.list}>
              {issues.slice(0, 6).map((i, n) => (
                <li key={n}>{i.message}</li>
              ))}
            </ul>
          </MessageBarBody>
        </MessageBar>
      )}

      <TabList className={s.fixed} selectedValue={tab} onTabSelect={(_, d) => setTab(d.value as OrgTab)} aria-label={ar ? 'أقسام الهيكل' : 'Org sections'}>
        {TABS.map((x) => (
          <Tab key={x.id} value={x.id}>
            {ar ? x.ar : x.en}
          </Tab>
        ))}
      </TabList>

      {tab === 'teams' && <TeamsPanel directory={dv.org} />}
      {tab === 'users' && <UsersPanel directory={dv.org} />}
      {tab === 'roles' && <RolesPanel directory={dv.org} catalog={dv.catalog} />}
      {tab === 'bus' && <BusinessUnitsPanel directory={dv.org} />}

      <DriftCard
        report={dv.drift}
        busy={!!dv.busy.drift}
        disabled={!dv.environment || dv.offline}
        lang={lang}
        area="org"
        onCheck={() => void dataverseStore.checkDrift(definition)}
        icon={<ShieldCheckmarkRegular />}
      />
    </>
  );
}
