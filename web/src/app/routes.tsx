import { Navigate, type RouteObject } from 'react-router';
import { AppShell } from './AppShell';
import { JourneyPage } from '@/features/journey/JourneyPage';
import { FormsPage } from '@/features/forms/FormsPage';
import { RulesSlaPage } from '@/features/rules/RulesSlaPage';
import { OrgPage } from '@/features/org/OrgPage';
import { DataPage } from '@/features/data/DataPage';
import { SimulatePage } from '@/features/simulate/SimulatePage';
import { VersionsPage } from '@/features/versions/VersionsPage';
import { DeployPage } from '@/features/deploy/DeployPage';
import { SettingsPage } from '@/features/settings/SettingsPage';

/** One route per mockup tab. Each feature folder owns its page and any nested routes. */
export const routes: RouteObject[] = [
  {
    path: '/',
    element: <AppShell />,
    children: [
      { index: true, element: <Navigate to="/journey" replace /> },
      { path: 'journey/*', element: <JourneyPage /> },
      { path: 'forms/*', element: <FormsPage /> },
      { path: 'rules/*', element: <RulesSlaPage /> },
      { path: 'org/*', element: <OrgPage /> },
      { path: 'data/*', element: <DataPage /> },
      { path: 'simulate/*', element: <SimulatePage /> },
      { path: 'versions/*', element: <VersionsPage /> },
      { path: 'deploy/*', element: <DeployPage /> },
      { path: 'settings/*', element: <SettingsPage /> },
      { path: '*', element: <Navigate to="/journey" replace /> },
    ],
  },
];
