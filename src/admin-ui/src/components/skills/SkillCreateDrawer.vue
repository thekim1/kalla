<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import type { Department, Level, Skill } from '@/api/types'
import AppIcon from '@/components/ui/AppIcon.vue'
import InlineError from '@/components/ui/InlineError.vue'
import SelectField from '@/components/ui/SelectField.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { useFormErrors } from '@/composables/useFormErrors'
import { COMMON, LEVEL_HELP, LEVEL_LABEL, SKILLS } from '@/utils/labels'

// Create skill (tools design §3.6): name, the Agent Skills name (from the name when empty), the owning department (a
// platform admin may choose the platform), level and description. The skill starts with an empty draft.
const props = defineProps<{ open: boolean; departments: Department[]; platform?: boolean }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'created', skill: Skill): void }>()

const LEVELS: Level[] = ['public', 'internal', 'sensitive']
/** The select's value for a platform skill (no department). */
const PLATFORM = 'platform'
const name = ref('')
const slug = ref('')
const departmentId = ref('')
const level = ref<Level | ''>('')
const description = ref('')
const saving = ref(false)
const form = useFormErrors({ name: 'skill-name', slug: 'skill-slug', departmentId: 'skill-department', classification: 'skill-level-public' })
const departmentOptions = computed(() => [
  // An inactive department owns nothing new (#1317), as the share list leaves it out.
  ...props.departments.filter((d) => d.isActive).map((d) => ({ value: d.id, label: d.name })),
  ...(props.platform ? [{ value: PLATFORM, label: SKILLS.platformSkill }] : []),
])

watch(
  () => props.open,
  (open) => {
    if (!open) return
    name.value = ''
    slug.value = ''
    level.value = ''
    description.value = ''
    const active = props.departments.filter((d) => d.isActive)
    departmentId.value = active.length === 1 && !props.platform ? active[0]!.id : ''
    form.clear()
  },
)

async function save(): Promise<void> {
  if (!form.validate({
    name: !name.value.trim() && SKILLS.nameRequired,
    departmentId: !departmentId.value && SKILLS.departmentRequired,
    classification: !level.value && SKILLS.levelRequired,
  })) return
  saving.value = true
  try {
    const created = await api.skills.create({
      name: name.value.trim(), slug: slug.value.trim() || null, departmentId: departmentId.value === PLATFORM ? null : departmentId.value,
      classification: level.value as Level, description: description.value.trim() || null,
    })
    emit('created', created)
    emit('update:open', false)
  } catch (e) {
    form.applyServerError(e)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <UiDrawer :open="open" :title="SKILLS.create" @update:open="emit('update:open', $event)">
    <form id="skill-create" class="grid gap-5" novalidate @submit.prevent="save">
      <TextField id="skill-name" v-model="name" :label="SKILLS.name" :error="form.errors.name" autocomplete="off" />
      <TextField id="skill-slug" v-model="slug" class="max-w-sm" :label="SKILLS.slug" :hint="SKILLS.slugHint" :error="form.errors.slug" autocomplete="off" />
      <SelectField
        id="skill-department" v-model="departmentId" class="max-w-sm" :label="SKILLS.department" :options="departmentOptions"
        :placeholder="SKILLS.chooseDepartment" :error="form.errors.departmentId"
      />
      <fieldset class="grid gap-2">
        <legend class="mb-1 font-medium">{{ SKILLS.level }}</legend>
        <label v-for="l in LEVELS" :key="l" class="flex cursor-pointer gap-3 rounded-card border border-border p-3 has-checked:bg-accent-soft has-checked:shadow-inset-selected">
          <input :id="`skill-level-${l}`" v-model="level" type="radio" name="skill-level" :value="l" class="mt-1" />
          <span><span class="block font-medium">{{ LEVEL_LABEL[l] }}</span><span class="block text-small text-fg-2">{{ LEVEL_HELP[l] }}</span></span>
        </label>
        <p v-if="form.errors.classification" class="flex items-start gap-1 text-small text-danger" data-test="level-error">
          <AppIcon name="error" :size="16" filled class="mt-px" />{{ form.errors.classification }}
        </p>
      </fieldset>
      <TextAreaField id="skill-description" v-model="description" :label="SKILLS.description" :hint="SKILLS.descriptionHint" />
      <InlineError v-if="form.formError.value" :message="form.formError.value" />
    </form>
    <template #footer>
      <UiButton variant="primary" type="submit" form="skill-create" :loading="saving" data-test="save">{{ SKILLS.create }}</UiButton>
      <UiButton variant="quiet" @click="emit('update:open', false)">{{ COMMON.cancel }}</UiButton>
    </template>
  </UiDrawer>
</template>
