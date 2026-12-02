<script setup lang="ts">
import { computed, onMounted, ref, useId, watch } from 'vue'
import { api } from '@/api'
import type { SkillLink, SkillSummary, SkillVersion } from '@/api/types'
import MenuButton, { type MenuItem } from '@/components/ui/MenuButton.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { formatNumber } from '@/utils/format'
import { ASSISTANT_SKILLS as L, LEVEL_LABEL } from '@/utils/labels'
import { SKILL_LIMITS } from '@/utils/skills'

// Skills on the Build tab (admin design §5.5.4; tools design §3.5, §3.9, §5.1 layer 3): one row per linked skill in link
// order with its served version, its tools and its size; **Uses tools** when a served version carries a tool the assistant
// does not exclude (the agent loop), and which inclusion applies: static, or progressive above the 4,000-token budget.
// Add skill opens a picker of the served skills the assistant's department may use as far as the user can tell: the
// platform's, the department's own and those shared with the user (the API checks V12 on save and publish); the row's
// ⋯ menu moves it and removes it. Tools linked directly (B-105) count for Uses tools and the inclusion mode. The excluded
// tools are kept as loaded: choosing them needs the tools' names, which arrive with the Tool servers page (B-98).
const props = defineProps<{ modelValue: SkillLink[]; departmentId: string; directTools?: number; disabled?: boolean }>()
const emit = defineEmits<{ (e: 'update:modelValue', value: SkillLink[]): void }>()
const uid = useId()
const skills = ref<SkillSummary[]>([])
/** Served versions by `id@label`, for their tools and size. */
const versions = ref<Record<string, SkillVersion | null>>({})
const picking = ref(false)

const byId = computed(() => new Map(skills.value.map((s) => [s.id, s])))
const servedOf = (link: SkillLink): SkillVersion | null => {
  const s = byId.value.get(link.skillId)
  return s?.servedVersion ? (versions.value[`${s.id}@${s.servedVersion}`] ?? null) : null
}
const toolsUsed = (link: SkillLink) => (servedOf(link)?.toolIds ?? []).filter((t) => !link.excludedToolIds.includes(t)).length
const usesTools = computed(() => (props.directTools ?? 0) > 0 || props.modelValue.some((l) => toolsUsed(l) > 0))
const totalTokens = computed(() => props.modelValue.reduce((sum, l) => sum + (servedOf(l)?.tokens ?? 0), 0))
const mode = computed(() => {
  if (!usesTools.value) return L.modeRag
  return totalTokens.value <= SKILL_LIMITS.staticSkillTokens ? L.modeStatic : L.modeProgressive(formatNumber(totalTokens.value))
})
const usable = (s: SkillSummary) => s.departmentId === null || s.departmentId === props.departmentId || s.shared
const candidates = computed(() => skills.value.filter((s) => s.servedVersion && usable(s) && !props.modelValue.some((l) => l.skillId === s.id)))

async function loadVersions(): Promise<void> {
  const wanted = props.modelValue.map((l) => byId.value.get(l.skillId)).filter((s): s is SkillSummary => !!s?.servedVersion)
  await Promise.all(wanted.map(async (s) => {
    const key = `${s.id}@${s.servedVersion}`
    if (key in versions.value) return
    const v = await api.skills.version(s.id, s.servedVersion!).catch(() => null)
    versions.value = { ...versions.value, [key]: v }
  }))
}

onMounted(async () => {
  skills.value = await api.skills.list({ pageSize: 200 }).then((p) => p.items).catch(() => [])
  await loadVersions()
})
watch(() => props.modelValue.map((l) => l.skillId).join(), () => void loadVersions())

const nameOf = (id: string) => byId.value.get(id)?.name ?? L.unknownSkill
function owner(s: SkillSummary | undefined): string | null {
  if (!s) return null
  if (!s.departmentId) return L.platform
  return s.shared ? L.shared : null
}

/** Served version · level · size · tools used of the version's (and how many are excluded), on one line. */
function details(link: SkillLink): string {
  const s = byId.value.get(link.skillId)!
  const v = servedOf(link)
  const tools = v?.toolIds.length
    ? [L.tools(toolsUsed(link), v.toolIds.length) + (link.excludedToolIds.length ? ` (${L.excluded(link.excludedToolIds.length)})` : '')]
    : []
  return [L.served(s.servedVersion!), LEVEL_LABEL[s.classification], ...(v ? [L.tokens(formatNumber(v.tokens))] : []), ...tools].join(' · ')
}

function menu(index: number): MenuItem[] {
  return [
    ...(index > 0 ? [{ key: 'up', label: L.moveUp }] : []),
    ...(index < props.modelValue.length - 1 ? [{ key: 'down', label: L.moveDown }] : []),
    { key: 'remove', label: L.remove, icon: 'close', danger: true },
  ]
}

function onMenu(index: number, key: string): void {
  const next = [...props.modelValue]
  if (key === 'remove') next.splice(index, 1)
  else {
    const to = key === 'up' ? index - 1 : index + 1
    ;[next[index], next[to]] = [next[to]!, next[index]!]
  }
  emit('update:modelValue', next)
}

function add(s: SkillSummary): void {
  emit('update:modelValue', [...props.modelValue, { skillId: s.id, excludedToolIds: [] }])
  picking.value = false
}
</script>

<template>
  <fieldset class="grid gap-2" data-test="skills" :aria-describedby="modelValue.length ? `${uid}-mode` : undefined">
    <legend class="mb-1 font-medium">{{ L.title }}</legend>
    <p class="text-small text-fg-2">{{ L.hint }}</p>
    <p v-if="modelValue.length === 0" class="text-fg-3">{{ L.none }}</p>
    <template v-else>
      <ol class="divide-y divide-border rounded-card border border-border">
        <li v-for="(link, i) in modelValue" :key="link.skillId" class="flex flex-wrap items-center gap-x-3 gap-y-1 px-3 py-2.5" :data-test="`skill-${link.skillId}`">
          <span class="min-w-0 flex-1">
            <span class="font-medium">{{ nameOf(link.skillId) }}</span>
            <span v-if="owner(byId.get(link.skillId))" class="text-fg-2"> ({{ owner(byId.get(link.skillId)) }})</span>
            <span v-if="byId.get(link.skillId)?.servedVersion" class="block text-small text-fg-2" data-test="skill-details">{{ details(link) }}</span>
            <span v-else class="block text-small text-warn" data-test="skill-details">{{ L.notServed }}</span>
          </span>
          <UiBadge v-if="toolsUsed(link) > 0" tone="accent" :label="L.usesTools" data-test="skill-uses-tools" />
          <MenuButton v-if="!disabled" size="sm" :label="L.linkMenu(nameOf(link.skillId))" :items="menu(i)" @select="onMenu(i, $event)" />
        </li>
      </ol>
    </template>
    <p v-if="modelValue.length" :id="`${uid}-mode`" class="text-small text-fg-2" data-test="skill-mode">
      <template v-if="usesTools"><strong class="font-medium">{{ L.usesTools }}.</strong> {{ L.usesToolsHint }} </template>
      <template v-if="directTools">{{ L.directTools(directTools) }} </template>{{ mode }}
    </p>
    <div v-if="!disabled"><UiButton icon="add" data-test="add-skill" @click="picking = true">{{ L.add }}</UiButton></div>
  </fieldset>
  <UiDrawer v-model:open="picking" :title="L.pickerTitle">
    <p v-if="candidates.length === 0" class="text-fg-3">{{ L.pickerEmpty }}</p>
    <ul v-else class="grid gap-2" data-test="skill-picker">
      <li v-for="s in candidates" :key="s.id" class="flex flex-wrap items-center justify-between gap-3 rounded-card border border-border p-3">
        <span class="grid gap-0.5">
          <span class="font-medium">{{ s.name }}</span>
          <span class="text-small text-fg-2">{{ [L.served(s.servedVersion!), LEVEL_LABEL[s.classification], owner(s)].filter(Boolean).join(' · ') }}</span>
        </span>
        <UiButton size="sm" variant="primary" :aria-label="L.pickerAdd(s.name)" @click="add(s)">{{ L.add }}</UiButton>
      </li>
    </ul>
  </UiDrawer>
</template>
