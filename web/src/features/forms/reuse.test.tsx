import { fireEvent, screen, within } from '@testing-library/react';
import { blankService } from '@/state/newService';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { createFormForStep, existingFields, insertField, newField, reuseField, updateForm } from './model';
import { FormsPage } from './FormsPage';
import { DefinitionProvider } from '@/state/DefinitionContext';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import { render } from '@testing-library/react';

/** Contact-us shape: portal submit form with two fields, back-office review step with an empty form. */
function contactUs(): ServiceDefinition {
  let d = blankService({ id: 'contactUs', code: 'CONTACT', nameEn: 'Contact Us' });
  d = {
    ...d,
    journey: {
      ...d.journey,
      steps: [...d.journey.steps, { id: 'review', type: 'task', name: { en: 'Review' }, channel: 'backoffice' }],
    },
  };
  d = createFormForStep(createFormForStep(d, 'submit'), 'review');
  const submit = d.forms!.find((f) => f.id === 'submitForm')!;
  const email = { ...newField(d, submit, 'email'), id: 'email', label: { en: 'Email' }, required: true };
  const msg = { ...newField(d, submit, 'multiline'), id: 'message', label: { en: 'Message' } };
  email.binding = { mode: 'owned', column: 'vsd_email' };
  msg.binding = { mode: 'owned', column: 'vsd_message' };
  d = updateForm(d, 'submitForm', (f) => insertField(insertField(f, 'main', 0, email), 'main', 1, msg));
  return d;
}

describe('reuse fields across forms', () => {
  it('lists stored fields from other forms, once per column', () => {
    const d = contactUs();
    const review = d.forms!.find((f) => f.id === 'reviewForm')!;
    expect(existingFields(d, review).map((x) => x.field.id)).toEqual(['email', 'message']);

    const copy = reuseField(review, existingFields(d, review)[0].field, true);
    expect(copy).toMatchObject({ id: 'email', readOnly: true, binding: { mode: 'owned', column: 'vsd_email' } });
    expect(copy.required).toBeUndefined();

    const withEmail = updateForm(d, 'reviewForm', (f) => insertField(f, 'main', 0, copy));
    const review2 = withEmail.forms!.find((f) => f.id === 'reviewForm')!;
    expect(existingFields(withEmail, review2).map((x) => x.field.id)).toEqual(['message']);
  });

  it('adds an existing field read-only on the back-office form', () => {
    render(
      <DefinitionProvider initial={contactUs()}>
        <FluentProvider theme={webLightTheme}>
          <FormsPage />
        </FluentProvider>
      </DefinitionProvider>,
    );
    fireEvent.click(within(screen.getByRole('toolbar', { name: 'Journey steps' })).getByRole('button', { name: /^Review/ }));
    const group = screen.getByRole('group', { name: 'Fields from other forms' });
    expect(within(group).getByRole('checkbox', { name: 'Add as read-only' })).toBeChecked();
    fireEvent.click(within(group).getByRole('button', { name: 'Add existing Email' }));
    expect(within(screen.getByRole('group', { name: 'Fields from other forms' })).queryByRole('button', { name: 'Add existing Email' })).toBeNull();
    expect(screen.getByRole('checkbox', { name: 'Read only' })).toBeChecked();
  });
});
