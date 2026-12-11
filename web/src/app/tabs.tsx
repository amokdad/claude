import type { ReactElement } from 'react';
import {
  bundleIcon,
  FlowchartFilled,
  FlowchartRegular,
  FormFilled,
  FormRegular,
  BranchForkFilled,
  BranchForkRegular,
  PeopleTeamFilled,
  PeopleTeamRegular,
  DatabaseFilled,
  DatabaseRegular,
  PlayFilled,
  PlayRegular,
  HistoryFilled,
  HistoryRegular,
  CloudArrowUpFilled,
  CloudArrowUpRegular,
} from '@fluentui/react-icons';

const Journey = bundleIcon(FlowchartFilled, FlowchartRegular);
const Forms = bundleIcon(FormFilled, FormRegular);
const Rules = bundleIcon(BranchForkFilled, BranchForkRegular);
const Org = bundleIcon(PeopleTeamFilled, PeopleTeamRegular);
const Data = bundleIcon(DatabaseFilled, DatabaseRegular);
const Simulate = bundleIcon(PlayFilled, PlayRegular);
const Versions = bundleIcon(HistoryFilled, HistoryRegular);
const Deploy = bundleIcon(CloudArrowUpFilled, CloudArrowUpRegular);

/** Tab order matches the agreed mockup. Path is the route segment; one feature folder per tab. */
export interface TabDef {
  id: string;
  label: { en: string; ar: string };
  icon: ReactElement;
  /** Icon in its selected (filled) state, used for the active sidebar item. */
  activeIcon: ReactElement;
  /** Sidebar section: designing the service, or proving and shipping it. */
  group: 'design' | 'ship';
}

export const TABS: TabDef[] = [
  { id: 'journey', label: { en: 'Journey', ar: 'الرحلة' }, icon: <Journey />, activeIcon: <Journey filled />, group: 'design' },
  { id: 'forms', label: { en: 'Forms', ar: 'النماذج' }, icon: <Forms />, activeIcon: <Forms filled />, group: 'design' },
  { id: 'rules', label: { en: 'Rules & SLA', ar: 'القواعد ومستوى الخدمة' }, icon: <Rules />, activeIcon: <Rules filled />, group: 'design' },
  { id: 'org', label: { en: 'Org', ar: 'الهيكل التنظيمي' }, icon: <Org />, activeIcon: <Org filled />, group: 'design' },
  { id: 'data', label: { en: 'Data', ar: 'البيانات' }, icon: <Data />, activeIcon: <Data filled />, group: 'design' },
  { id: 'simulate', label: { en: 'Simulate', ar: 'المحاكاة' }, icon: <Simulate />, activeIcon: <Simulate filled />, group: 'ship' },
  { id: 'versions', label: { en: 'Versions', ar: 'الإصدارات' }, icon: <Versions />, activeIcon: <Versions filled />, group: 'ship' },
  { id: 'deploy', label: { en: 'Deploy', ar: 'النشر' }, icon: <Deploy />, activeIcon: <Deploy filled />, group: 'ship' },
];
