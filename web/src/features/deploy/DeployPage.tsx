import { useState } from 'react';
import { Button, MessageBar, MessageBarBody } from '@fluentui/react-components';
import { useDefinition } from '@/state/DefinitionContext';
import { PageHeader } from '@/shared/PageHeader';
import { api } from '@/api/client';

/** Validate, compile and deploy to an environment. Owned by the Versions & Deploy workstream. */
export function DeployPage() {
  const { definition, lang } = useDefinition();
  const [result, setResult] = useState<string>();
  const validate = async () => {
    try {
      const r = await api.validate(definition);
      setResult(r.valid ? `Valid · ${r.issues.length} warnings` : `${r.issues.length} issues`);
    } catch (e) {
      setResult(String(e));
    }
  };
  return (
    <>
      <PageHeader title={lang === 'ar' ? 'النشر' : 'Deploy'} subtitle="Validate, compile and deploy to Dataverse + Power Pages" stub actions={<Button onClick={validate}>Validate</Button>} />
      {result && (
        <MessageBar>
          <MessageBarBody>{result}</MessageBarBody>
        </MessageBar>
      )}
    </>
  );
}
