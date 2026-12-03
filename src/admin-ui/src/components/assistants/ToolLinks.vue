<script setup lang="ts">
import { computed, onMounted, ref, useId, watch } from 'vue'
import { api } from '@/api'
import type { ToolSummary } from '@/api/types'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { ASSISTANT_SKILLS, ASSISTANT_TOOLS as L, COMMON, TOOL_SERVER } from '@/utils/labels'

// Tools linked directly on the Build tab (B-105, B-98; tools design §5.1 layer 2): one row per tool in link order, as
// server/name, with a note when it is not usable (not active, not allowed or not granted to the assistant's department, V12,
// which the API also warns about). Add tool opens a picker of the active, allowed tools granted to the department (a grant or
// every department); at most 20. Any tool makes the assistant answer with tools (Uses tools).
const props = defineProps<{ modelValue: { toolId: string }[]; departmentId: string; disabled?: boolean }>()
const emit = defineEmits<{ (e: 'update:modelValue', value: { toolId: string }[]): void }>()
const uid = useId()
const MAX_TOOLS = 20

const tools = ref<ToolSummary[]>([])
/** Tool ids granted to the assistant's department, read when the picker opens (a tool for every department needs no read). */
const granted = ref<Set<string>>(new Set())
const picking = ref(false)
const loadingPicker = ref(false)

const byId = computed(() => new Map(tools.value.map((t) => [t.id, t])))
const label = (t: ToolSummary) => `${t.serverSlug}/${t.name}`
const nameOf = (id: string) => {
  const t = byId.value.get(id)
  return t ? label(t) : L.unknownTool
}
const usable = (t: ToolSummary | undefined) => !!t && t.state === 'active' && t.isAllowed && (t.allDepartments || granted.value.has(t.id))
const candidates = computed(() =>
  tools.value.filter((t) => t.state === 'active' && t.isAllowed && (t.allDepartments || granted.value.has(t.id)) && !props.modelValue.some((l) => l.toolId === t.id)),
)

async function readGrants(ids: string[]): Promise<void> {
  const found = await Promise.all(
    ids.map(async (id) => ((await api.tools.grants(id).catch(() => null))?.grants.some((g) => g.departmentId === props.departmentId) ? id : null)),
  )
  granted.value = new Set([...granted.value, ...found.filter((id): id is string => id !== null)])
}

/** The linked tools whose grant has been read for the current department. */
const checked = new Set<string>()

/**
 * The linked tools' grants, for the not-usable note (#1325): read for each linked tool once the list, the department and the
 * draft's links have arrived, whichever comes last, and again for a tool linked later or another department.
 */
async function readLinkedGrants(): Promise<void> {
  if (!props.departmentId || tools.value.length === 0) return
  const ids = props.modelValue.map((l) => l.toolId).filter((id) => !checked.has(id) && byId.value.get(id) && !byId.value.get(id)!.allDepartments)
  ids.forEach((id) => checked.add(id))
  await readGrants(ids)
}

onMounted(async () => {
  tools.value = await api.tools.list().catch(() => [])
  await readLinkedGrants()
})

watch(() => props.departmentId, () => {
  checked.clear()
  granted.value = new Set()
  void readLinkedGrants()
})
watch(() => props.modelValue.map((l) => l.toolId).join(','), () => void readLinkedGrants())

async function openPicker(): Promise<void> {
  picking.value = true
  loadingPicker.value = true
  try {
    await readGrants(tools.value.filter((t) => t.state === 'active' && t.isAllowed && !t.allDepartments && !granted.value.has(t.id)).map((t) => t.id))
  } finally {
    loadingPicker.value = false
  }
}

function add(t: ToolSummary): void {
  emit('update:modelValue', [...props.modelValue, { toolId: t.id }])
  picking.value = false
}

function remove(index: number): void {
  const next = [...props.modelValue]
  next.splice(index, 1)
  emit('update:modelValue', next)
}
</script>

<template>
  <fieldset class="grid gap-2" data-test="tools" :aria-describedby="`${uid}-hint`">
    <legend class="mb-1 font-medium">{{ L.title }}</legend>
    <p :id="`${uid}-hint`" class="text-small text-fg-2">{{ L.hint }}</p>
    <p v-if="modelValue.length === 0" class="text-fg-3">{{ L.none }}</p>
    <ol v-else class="divide-y divide-border rounded-card border border-border">
      <li v-for="(link, i) in modelValue" :key="link.toolId" class="flex flex-wrap items-center gap-x-3 gap-y-1 px-3 py-2.5" :data-test="`tool-${link.toolId}`">
        <span class="min-w-0 flex-1">
          <span class="font-mono">{{ nameOf(link.toolId) }}</span>
          <span v-if="byId.get(link.toolId)?.title" class="block text-small text-fg-2">{{ byId.get(link.toolId)!.title }}</span>
          <span v-if="!usable(byId.get(link.toolId))" class="block text-small text-warn" data-test="tool-not-usable">{{ L.notUsable }}</span>
        </span>
        <UiBadge tone="accent" :label="ASSISTANT_SKILLS.usesTools" />
        <UiButton v-if="!disabled" size="sm" variant="quiet" icon="close" :aria-label="L.remove(nameOf(link.toolId))" :data-test="`remove-tool-${link.toolId}`" @click="remove(i)">
          {{ ASSISTANT_SKILLS.remove }}
        </UiButton>
      </li>
    </ol>
    <p v-if="modelValue.length" class="text-small text-fg-3 tabular">{{ L.count(modelValue.length) }}</p>
    <div v-if="!disabled && modelValue.length < MAX_TOOLS"><UiButton icon="add" data-test="add-tool" @click="openPicker">{{ L.add }}</UiButton></div>
  </fieldset>
  <UiDrawer v-model:open="picking" :title="L.pickerTitle" :description="L.pickerLead">
    <p v-if="loadingPicker" class="text-fg-3" role="status">{{ COMMON.loading }}</p>
    <p v-else-if="candidates.length === 0" class="text-fg-3" data-test="tool-picker-empty">{{ L.pickerEmpty }}</p>
    <ul v-else class="grid gap-2" data-test="tool-picker">
      <li v-for="t in candidates" :key="t.id" class="flex flex-wrap items-center justify-between gap-3 rounded-card border border-border p-3">
        <span class="grid gap-0.5">
          <span class="font-mono">{{ label(t) }}</span>
          <span class="text-small text-fg-2">{{ [t.title, TOOL_SERVER.riskLevels[t.riskLevel]].filter(Boolean).join(' · ') }}</span>
        </span>
        <UiButton size="sm" variant="primary" :aria-label="L.pickerAdd(label(t))" :data-test="`pick-${t.id}`" @click="add(t)">{{ L.add }}</UiButton>
      </li>
    </ul>
  </UiDrawer>
</template>
