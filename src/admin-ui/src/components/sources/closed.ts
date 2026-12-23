import { type Ref, watch } from 'vue'
import type { ClosedAnswers, SourceReaders } from '@/api/types'
import { CLOSED } from '@/utils/labels'

/** The answers of a website that isn't open to everyone as the form holds them. */
export interface ClosedForm {
  readers: SourceReaders | ''
  everyoneGetsAnswers: boolean
  ownerAgreed: boolean
  ownerAgreedBy: string
  ownerAgreedOn: string
}

export type ClosedField = 'readers' | 'everyoneGetsAnswers' | 'ownerAgreed' | 'ownerAgreedBy' | 'ownerAgreedOn'

export const newClosedForm = (): ClosedForm => ({ readers: '', everyoneGetsAnswers: false, ownerAgreed: false, ownerAgreedBy: '', ownerAgreedOn: '' })

/** The API's field names of the answers and the controls that hold them, for `useFormErrors`. */
export const closedFieldIds = (idPrefix: string): Record<`closed.${ClosedField}`, string> => ({
  'closed.readers': `${idPrefix}-readers-everyone`,
  'closed.everyoneGetsAnswers': `${idPrefix}-everyone-gets`,
  'closed.ownerAgreed': `${idPrefix}-owner-agreed`,
  'closed.ownerAgreedBy': `${idPrefix}-agreed-by`,
  'closed.ownerAgreedOn': `${idPrefix}-agreed-on`,
})

/** The answers that can't be saved: Källa can't keep these pages from the others. */
export const refusedReaders = (readers: SourceReaders | ''): readers is 'some' | 'mixed' => readers === 'some' || readers === 'mixed'

/** What is missing, by the API's field names. The API checks the same. */
export function closedErrors(form: ClosedForm, today: string): Partial<Record<`closed.${ClosedField}`, string | false>> {
  return {
    'closed.readers': !form.readers && CLOSED.readersRequired,
    'closed.everyoneGetsAnswers': !form.everyoneGetsAnswers && CLOSED.confirmRequired,
    'closed.ownerAgreed': !form.ownerAgreed && CLOSED.confirmRequired,
    'closed.ownerAgreedBy': !form.ownerAgreedBy.trim() && CLOSED.agreedByRequired,
    'closed.ownerAgreedOn': (!/^\d{4}-\d{2}-\d{2}$/.test(form.ownerAgreedOn) || form.ownerAgreedOn > today) && CLOSED.agreedOnRequired,
  }
}

/** Takes an answer's error away as soon as the answer is valid, instead of at the next save: a ticked box must not still say that it isn't. */
export function useClosedErrors(answers: Ref<ClosedForm>, errors: Partial<Record<string, string>>): void {
  watch(answers, (form) => {
    for (const [field, problem] of Object.entries(closedErrors(form, todayInSweden()))) if (!problem) delete errors[field]
  }, { deep: true })
}

export const closedAnswers = (form: ClosedForm): ClosedAnswers => ({
  readers: form.readers as SourceReaders,
  everyoneGetsAnswers: form.everyoneGetsAnswers,
  ownerAgreed: form.ownerAgreed,
  ownerAgreedBy: form.ownerAgreedBy.trim(),
  ownerAgreedOn: form.ownerAgreedOn,
})

/** Today as the API counts days (Europe/Stockholm), `YYYY-MM-DD`. */
export const todayInSweden = (now = new Date()): string => new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Stockholm' }).format(now)

/** App kinds that don't tell Källa who is asking: one key for everyone who can open the app. */
export const withoutUsers = (kind: string): boolean => kind === 'integration' || kind === 'entra-app'
