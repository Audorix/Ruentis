import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationKnowledgeSection } from './OrganizationKnowledgeSection';

const base = '/api/v1/organizations/o1/knowledge';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const tests = { [`GET ${base}/tests`]: () => json(200, { questions: [], runs: [], reason: null, receiver: null }) };
const question = {
  id: 'k1', kind: 'question', title: 'When are you open?', address: null, fileName: null, inUse: true, approvedBy: 'Ana',
  approvedAtUtc: '2027-01-01T10:00:00Z', changedAtUtc: '2027-01-01T10:00:00Z', checkedAtUtc: null, problem: null,
};
const page = { ...question, id: 'k2', kind: 'page', title: 'Returns', address: 'https://help.example.org/returns', checkedAtUtc: '2027-01-01T10:00:00Z' };

describe('Approved knowledge (Phase 98)', () => {
  beforeAll(async () => {
    await initI18n();
    await i18n.changeLanguage('en');
  });
  beforeEach(() => resetCsrfToken());

  it('adds, changes and withdraws a question', async () => {
    let all: unknown[] = [];
    const sent: unknown[] = [];
    mockFetch({
      ...csrf,
      ...tests,
      [`GET ${base}`]: () => json(200, all),
      [`GET ${base}/k1`]: () => json(200, { id: 'k1', title: question.title, text: 'From 9 to 5.' }),
      [`POST ${base}/questions`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        all = [question];
        return json(200, question);
      },
      [`PUT ${base}/k1`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        return json(200, question);
      },
      [`DELETE ${base}/k1`]: () => {
        all = [];
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationKnowledgeSection organizationId="o1" />);
    await screen.findByText('Nothing has been added yet.');
    expect(screen.getByRole('button', { name: 'Add' })).toBeDisabled();
    await user.type(screen.getByRole('textbox', { name: 'Question' }), question.title);
    await user.type(screen.getByLabelText('Answer'), 'From 9 to 5.');
    await user.click(screen.getByRole('button', { name: 'Add' }));
    expect(await screen.findByText(question.title)).toBeInTheDocument();
    expect(screen.getByText(/Approved by Ana/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: `Change ${question.title}` }));
    const form = within(await screen.findByRole('form', { name: `Change ${question.title}` }));
    await user.type(form.getByLabelText('Answer'), ' Always.');
    await user.click(form.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(sent).toEqual([
      { question: question.title, answer: 'From 9 to 5.' },
      { title: question.title, answer: 'From 9 to 5. Always.' },
    ]));

    await user.click(await screen.findByRole('button', { name: `Withdraw ${question.title}` }));
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Withdraw' }));
    expect(await screen.findByText('Nothing has been added yet.')).toBeInTheDocument();
  });

  it('says why a page cannot be read, and whether it is still used', async () => {
    let gone = false;
    mockFetch({
      ...csrf,
      ...tests,
      [`GET ${base}`]: () => json(200, [gone ? { ...page, inUse: false, problem: 'knowledge_page_gone' } : { ...page, problem: 'knowledge_page_unreachable' }]),
      [`GET ${base}/k2`]: () => json(200, { id: 'k2', title: 'Returns', text: 'Within 30 days.' }),
      [`POST ${base}/k2/check`]: () => {
        gone = true;
        return json(200, page);
      },
      [`POST ${base}/pages`]: () => json(400, { code: 'validation_failed', errors: { address: ['knowledge_page_not_allowed'] } }),
    });
    const user = userEvent.setup();
    render(<OrganizationKnowledgeSection organizationId="o1" />);
    expect(await screen.findByText(/cannot be reached.*still used for up to 7 days/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Text of Returns' }));
    expect(await screen.findByText('Within 30 days.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Read Returns again' }));
    expect(await screen.findByText(/does not exist.*not used for answers/)).toBeInTheDocument();
    expect(screen.queryByText('Within 30 days.')).not.toBeInTheDocument();

    await user.click(screen.getByLabelText('Web page'));
    await user.type(screen.getByLabelText('Address of the page'), 'https://10.0.0.1/');
    await user.click(screen.getByRole('button', { name: 'Add' }));
    expect(await screen.findByText('This address is not public.')).toBeInTheDocument();
    expect(screen.getByLabelText('Address of the page')).toHaveValue('https://10.0.0.1/');
  });

  it('uploads several documents, and a newer file for one', async () => {
    const names: string[] = [];
    const take = (init?: RequestInit) => {
      names.push(((init?.body as FormData).get('file') as File).name);
      return json(200, question);
    };
    mockFetch({
      ...csrf,
      ...tests,
      [`GET ${base}`]: () => json(200, [{ ...question, id: 'k3', kind: 'document', title: 'Warranty', fileName: 'Warranty.docx' }]),
      [`GET ${base}/k3`]: () => json(200, { id: 'k3', title: 'Warranty', text: 'Two years.' }),
      [`POST ${base}/documents`]: take,
      [`POST ${base}/k3/file`]: take,
    });
    const user = userEvent.setup();
    render(<OrganizationKnowledgeSection organizationId="o1" />);
    await user.click(await screen.findByLabelText('Document'));
    await user.upload(screen.getByLabelText('Files'), [new File(['a'], 'a.txt'), new File(['b'], 'b.md')]);
    await waitFor(() => expect(names).toEqual(['a.txt', 'b.md']));
    await user.click(screen.getByRole('button', { name: 'Change Warranty' }));
    await user.upload(await screen.findByLabelText('Replace with a newer file'), new File(['c'], 'c.txt'));
    await waitFor(() => expect(names).toEqual(['a.txt', 'b.md', 'c.txt']));
  });
});
