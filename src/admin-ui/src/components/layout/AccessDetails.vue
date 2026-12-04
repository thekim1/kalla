<script setup lang="ts">
import { computed } from 'vue'
import type { Department, Role } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { DEPARTMENT_SOURCE_LABEL, OVERVIEW, ROLE_LABEL } from '@/utils/labels'
import UiBadge from '@/components/ui/UiBadge.vue'

/**
 * Your access (admin design §5.5.1 item 1): the roles and departments the sign-in gave, and where each department came
 * from. Shown by Home's drawer and by the user menu's dialog (B-112), so both say the same. `synced` names the
 * departments: null while unread (the codes alone), and a code it lacks is an unknown department. Versions names the
 * running Källa release and the AI gateway's, from the user document.
 */
const props = defineProps<{ synced: Department[] | null }>()

const auth = useAuthStore()
const roles = computed(() => auth.roles.filter((r): r is Role => r in ROLE_LABEL))
const departments = computed(() =>
  auth.departmentSources.map((d) => ({ ...d, name: props.synced ? (props.synced.find((s) => s.costCenterCode === d.code)?.name ?? null) : undefined })),
)
</script>

<template>
  <dl class="grid gap-5">
    <div>
      <dt class="text-small font-medium text-fg-2">{{ OVERVIEW.roles }}</dt>
      <dd class="mt-2">
        <ul v-if="roles.length" class="flex flex-wrap gap-2" data-test="roles">
          <li v-for="role in roles" :key="role"><UiBadge tone="accent" :label="ROLE_LABEL[role]" /></li>
        </ul>
        <p v-else class="text-fg-2">{{ OVERVIEW.noRoles }}</p>
      </dd>
    </div>
    <div>
      <dt class="text-small font-medium text-fg-2">{{ OVERVIEW.departments }}</dt>
      <dd class="mt-2">
        <p v-if="auth.isPlatformAdmin" class="mb-2 text-small text-fg-3">{{ OVERVIEW.allDepartments }}</p>
        <ul v-if="departments.length" class="flex flex-col gap-1.5" data-test="departments">
          <li v-for="d in departments" :key="d.code" class="flex flex-wrap items-center gap-x-2 gap-y-1">
            <span v-if="d.name" class="font-medium" lang="sv">{{ d.name }} <span class="tabular text-small font-normal text-fg-3">{{ d.code }}</span></span>
            <span v-else-if="d.name === null" class="font-medium">{{ OVERVIEW.unknownDepartment(d.code) }}</span>
            <span v-else class="tabular font-medium">{{ d.code }}</span>
            <UiBadge :tone="d.source === 'group' ? 'ok' : 'neutral'" :label="DEPARTMENT_SOURCE_LABEL[d.source]" />
          </li>
        </ul>
        <p v-else class="text-fg-2">{{ OVERVIEW.noDepartments }}</p>
      </dd>
    </div>
    <div v-if="auth.versions">
      <dt class="text-small font-medium text-fg-2">{{ OVERVIEW.versions }}</dt>
      <dd class="mt-2">
        <ul class="flex flex-col gap-1.5" data-test="versions">
          <li class="tabular" data-test="version-kalla">{{ OVERVIEW.kallaVersion(auth.versions.kalla) }}</li>
          <li class="tabular" data-test="version-fors">
            {{ auth.versions.fors ? OVERVIEW.gatewayVersion(auth.versions.fors) : OVERVIEW.gatewayVersionUnknown }}
          </li>
        </ul>
      </dd>
    </div>
  </dl>
</template>
