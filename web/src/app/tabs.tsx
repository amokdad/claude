import type { ReactElement } from 'react';
import {
  FlowchartRegular,
  FormRegular,
  BranchForkRegular,
  PeopleTeamRegular,
  DatabaseRegular,
  PlayRegular,
  HistoryRegular,
  CloudArrowUpRegular,
} from '@fluentui/react-icons';

/** Tab order matches the agreed mockup. Path is the route segment; one feature folder per tab. */
export interface TabDef {
  id: string;
  label: { en: string; ar: string };
  icon: ReactElement;
}

export const TABS: TabDef[] = [
  { id: 'journey', label: { en: 'Journey', ar: 'الرحلة' }, icon: <FlowchartRegular /> },
  { id: 'forms', label: { en: 'Forms', ar: 'النماذج' }, icon: <FormRegular /> },
  { id: 'rules', label: { en: 'Rules & SLA', ar: 'القواعد ومستوى الخدمة' }, icon: <BranchForkRegular /> },
  { id: 'org', label: { en: 'Org', ar: 'الهيكل التنظيمي' }, icon: <PeopleTeamRegular /> },
  { id: 'data', label: { en: 'Data', ar: 'البيانات' }, icon: <DatabaseRegular /> },
  { id: 'simulate', label: { en: 'Simulate', ar: 'المحاكاة' }, icon: <PlayRegular /> },
  { id: 'versions', label: { en: 'Versions', ar: 'الإصدارات' }, icon: <HistoryRegular /> },
  { id: 'deploy', label: { en: 'Deploy', ar: 'النشر' }, icon: <CloudArrowUpRegular /> },
];
