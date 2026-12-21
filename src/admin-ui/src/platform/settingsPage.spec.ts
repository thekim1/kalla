import { describe, expect, it } from 'vitest'
import { SETTINGS_PAGE } from '@/utils/labels'
import { settingsGroups } from './settingsPage'

describe('Settings page sections (admin design §5.10)', () => {
  it('groups the sections by what they affect, in order', () => {
    expect(settingsGroups().map((g) => [g.label, g.sections.map((s) => s.id)])).toEqual([
      [SETTINGS_PAGE.groups.answers, ['chat', 'prompt-texts', 'retrieval', 'assistant-templates']],
      [SETTINGS_PAGE.groups.content, ['crawl', 'site-profiles', 'worker', 'evaluation']],
      [SETTINGS_PAGE.groups.protection, ['data-protection', 'pii', 'retention', 'deletion-guard']],
      [SETTINGS_PAGE.groups.platform, ['network', 'identity', 'admin-assistant']],
    ])
    expect(SETTINGS_PAGE.groups.answers).toBe('Answers')
  })

  it('describes each section by the fields it has, not by settings it lacks (#1271 point 23)', () => {
    const d = SETTINGS_PAGE.descriptions
    // Processing has no concurrency field: its fields are the failure share, the spread and the default schedules; the
    // preview budget is not shown until a preview runs a language-model stage.
    expect(d.worker).not.toMatch(/at once/)
    expect(d.worker).toMatch(/degraded/)
    expect(d.worker).not.toMatch(/preview/)
    // Network has only the trusted proxies, and Retention only the audit log, deleted and quarantined files.
    expect(d.network).not.toMatch(/ports/)
    expect(d.retention).not.toMatch(/runs|reports/)
    expect(d.retention).toMatch(/audit log/)
  })
})
