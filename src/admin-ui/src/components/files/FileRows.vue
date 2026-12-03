<script setup lang="ts">
import { computed } from 'vue'
import type { UploadFile } from '@/api/types'
import { attachmentName, documentRoute, outcomeText, outcomeTone } from '@/components/documents/documents'
import AppIcon from '@/components/ui/AppIcon.vue'
import CheckField from '@/components/ui/CheckField.vue'
import MenuButton, { type MenuItem } from '@/components/ui/MenuButton.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { formatDateTime } from '@/utils/format'
import { DOCUMENT, FILES } from '@/utils/labels'
import { jobMessage } from '@/utils/messages'
import { baseName, groupByFolder, restorable, sizeText, stateTone } from './files'

// The rows of the Files list (admin design §5.5.7): grouped under folder headers when sorted by name (files without a
// folder first, under no header), else one list with each file's whole path. A row's name opens its details. An e-mail's
// attachments (B-104; connectors design §10) are listed under its row: each names the e-mail and links its own document
// page, with its outcome; they have no file of their own, so no selection and no Replace or Remove.
const props = defineProps<{
  files: UploadFile[]
  grouped: boolean
  selected: string[]
  canEdit: boolean
  showDeleted: boolean
  canRestore: boolean
  /** The source's knowledge base, whose Documents tab shows an attachment's page. */
  collectionId: string
}>()
const emit = defineEmits<{
  (e: 'update:selected', value: string[]): void
  (e: 'open', file: UploadFile): void
  (e: 'replace', file: UploadFile): void
  (e: 'restore', file: UploadFile): void
  (e: 'delete', file: UploadFile): void
}>()

const groups = computed(() => (props.grouped ? groupByFolder(props.files) : [{ folder: '', files: props.files }]))
const selectable = computed(() => props.canEdit && !props.showDeleted)
// Download joins when the API serves an uploaded file (§5.5.7 point 4); there is no endpoint for it yet.
const rowMenu: MenuItem[] = [
  { key: 'replace', label: FILES.replace, icon: 'swap_horiz' },
  { key: 'delete', label: FILES.removeOne, icon: 'delete', danger: true },
]

function toggle(id: string, on: boolean): void {
  emit('update:selected', on ? [...props.selected, id] : props.selected.filter((x) => x !== id))
}
</script>

<template>
  <div class="grid gap-4" data-test="file-list">
    <section v-for="group in groups" :key="group.folder" :aria-label="group.folder || undefined" :data-test="group.folder ? `folder-${group.folder}` : 'folder-root'">
      <h4 v-if="group.folder" class="mb-2 flex items-center gap-2 break-all text-small font-medium text-fg-2" data-test="folder-header">
        <AppIcon name="folder" :size="18" />{{ group.folder }}
      </h4>
      <ul class="grid gap-2">
        <li v-for="f in group.files" :key="f.id" class="flex flex-wrap items-center gap-3 border-b border-border pb-2" :data-test="`file-${f.id}`">
          <CheckField
            v-if="selectable" :model-value="selected.includes(f.id)" :label="FILES.select(f.fileName)" hide-label
            @update:model-value="toggle(f.id, $event)"
          />
          <span class="min-w-0 flex-1">
            <button
              type="button" class="block break-all text-left font-medium hover:underline" :aria-label="FILES.openDetails(f.fileName)" :data-test="`open-${f.id}`"
              @click="emit('open', f)"
            >
              {{ grouped ? baseName(f.fileName) : f.fileName }}
            </button>
            <span class="block text-small text-fg-3">
              {{ sizeText(f.bytes) }} · {{ showDeleted ? FILES.deletedAt : FILES.uploaded }} {{ formatDateTime(f.deletedAt ?? f.uploadedAt) }}
            </span>
            <span v-if="f.reason" class="block text-small text-danger">{{ jobMessage(f.reason) }}</span>
          </span>
          <UiBadge :tone="stateTone(f.state)" :label="FILES.states[f.state] ?? f.state" />
          <!-- A row's actions in its ⋯ menu (admin design §5.5.7 point 4, §5.12 rule 5): said once, not on every row. -->
          <MenuButton
            v-if="selectable" size="sm" :label="FILES.rowMenu(f.fileName)" :items="rowMenu" :data-test="`row-menu-${f.id}`"
            @select="$event === 'replace' ? emit('replace', f) : emit('delete', f)"
          />
          <template v-if="showDeleted && canRestore">
            <UiButton v-if="restorable(f)" size="sm" :aria-label="FILES.restoreLabel(f.fileName)" :data-test="`restore-${f.id}`" @click="emit('restore', f)">
              {{ FILES.restore }}
            </UiButton>
            <span v-else class="text-small text-fg-3" :data-test="`restore-expired-${f.id}`">{{ FILES.restoreExpired }}</span>
          </template>
          <ul
            v-if="!showDeleted && f.attachments?.length" class="grid basis-full gap-2 pl-8 max-md:pl-4" :aria-label="FILES.attachmentsOf(f.fileName)"
            :data-test="`attachments-${f.id}`"
          >
            <li v-for="a in f.attachments" :key="a.id" class="flex flex-wrap items-center gap-3" :data-test="`attachment-${a.id}`">
              <AppIcon name="attach_file" :size="18" class="text-fg-3" />
              <span class="min-w-0 flex-1">
                <RouterLink
                  :to="documentRoute(collectionId, a.id)" class="block break-all font-medium hover:underline" lang="sv"
                  :aria-label="DOCUMENT.openAttachment(attachmentName(a))" :data-test="`attachment-link-${a.id}`"
                >
                  {{ attachmentName(a) }}
                </RouterLink>
                <span class="block text-small text-fg-3">
                  {{ DOCUMENT.attachmentOf }}
                  <button
                    type="button" class="inline-flex min-h-6 items-center break-all text-accent-ink underline" :aria-label="FILES.openDetails(f.fileName)" :data-test="`attachment-parent-${a.id}`"
                    @click="emit('open', f)"
                  >{{ baseName(f.fileName) }}</button>
                </span>
                <span v-if="a.reason" class="block text-small text-fg-2">{{ jobMessage(a.reason) }}</span>
              </span>
              <UiBadge :tone="outcomeTone(a)" :label="outcomeText(a)" />
            </li>
          </ul>
        </li>
      </ul>
    </section>
  </div>
</template>
