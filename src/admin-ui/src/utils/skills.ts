import { isApiError } from '@/api/client'
import type { SkillEval, SkillEvals, SkillProblem } from '@/api/types'
import { SKILL } from './labels'
import { ERROR_MESSAGES, formatMessage } from './messages'
import { problemLines } from './problem'

/**
 * The skill editor's rules (tools design §3.1, §3.4, §3.9), mirrored from `SkillPackage` and `AssistantSkills` so the
 * editor can warn while typing; the admin API decides.
 */
export const SKILL_LIMITS = {
  description: 1_024,
  descriptionWarning: 300,
  body: 20_000,
  bodyWarning: 12_000,
  files: 20,
  questionsToPublish: 5,
  /** `Settings.Tools.StaticSkillTokens`' default (§3.9); the admin API does not expose the setting. */
  staticSkillTokens: 4_000,
  /** V12: an assistant without tools (§3.9). */
  ragSkillTokens: 6_000,
} as const

/** Estimated tokens, ⌈characters ÷ 3⌉ (chat design §6.3), as `SkillPackage.EstimateTokens`. */
export function estimateTokens(text: string | null | undefined): number {
  return Math.ceil((text?.length ?? 0) / 3)
}

/** `MAJOR.MINOR.PATCH` without pre-release or build tags (§3.5). */
export function isVersionLabel(label: string): boolean {
  return /^(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})$/.test(label.trim())
}

/** Negative, zero or positive as `a` is below, equal to or above `b`. */
export function compareLabels(a: string, b: string): number {
  const pa = a.split('.').map(Number)
  const pb = b.split('.').map(Number)
  for (let i = 0; i < 3; i++) {
    const d = (pa[i] ?? 0) - (pb[i] ?? 0)
    if (d !== 0) return d
  }
  return 0
}

/** The test questions as the rules count them: all, and those the skill should not answer (`kalla.expect_skill: false`). */
export function countQuestions(evals: SkillEval[]): { total: number; negative: number } {
  return { total: evals.length, negative: evals.filter((e) => e.kalla?.expect_skill === false).length }
}

/** The file's `evals` with ids 1…n in order, other members kept. */
export function numbered(evals: SkillEvals): SkillEvals {
  return { ...evals, evals: evals.evals.map((e, i) => ({ ...e, id: i + 1 })) }
}

/** A rule problem in plain words, with the objects it names. */
export function problemText(p: SkillProblem): string {
  const text = formatMessage(ERROR_MESSAGES[p.code] ?? p.code, p.params ?? undefined)
  return p.affected.length ? `${text} (${p.affected.join(', ')})` : text
}

/** A field of a refusal in words: `testQuestions.evals[2].prompt` is "Question 3", `files[0].path` "File 1". */
export function fieldName(field: string): string {
  const question = /^testQuestions\.evals\[(\d+)\]/.exec(field)
  if (question) return SKILL.question(Number(question[1]) + 1)
  const file = /^files\[(\d+)\]/.exec(field)
  if (file) return SKILL.fileField(Number(file[1]) + 1)
  const root = field.split(/[.[]/)[0] ?? field
  return SKILL.fieldNames[root] ?? field
}

interface BrokenAssistant {
  id: string
  name: string
  problems?: SkillProblem[]
}

/**
 * Every line of a skill refusal (admin design §4.2, §4.6): the format rules of a 400 (`skill_format` per field, with its
 * rule), else the problem's lines with the objects it names; a serve or roll back that would break assistants adds one
 * line per assistant with its problems (V18).
 */
export function refusalLines(error: unknown): string[] {
  if (!isApiError(error)) return problemLines(error)
  const coded = Object.entries(error.problem?.errorCodes ?? {}).flatMap(([field, entries]) => entries.map((c) => [field, c] as const))
  if (coded.length) {
    return coded.map(([field, c]) => SKILL.fieldLine(fieldName(field), formatMessage(ERROR_MESSAGES[c.code] ?? c.code, c.params)))
  }
  const lines = problemLines(error)
  const assistants = error.problem?.assistants
  if (error.problem?.code === 'serve_breaks_assistants' && Array.isArray(assistants)) {
    for (const a of assistants as BrokenAssistant[]) {
      lines.push(SKILL.assistantProblems(a.name, (a.problems ?? []).map(problemText).join(' ')))
    }
  }
  return lines
}
