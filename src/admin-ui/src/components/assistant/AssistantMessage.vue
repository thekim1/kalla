<script setup lang="ts">
import { computed, h, type FunctionalComponent, type VNode, type VNodeChild } from 'vue'
import { RouterLink, useRouter } from 'vue-router'
import AppIcon from '@/components/ui/AppIcon.vue'
import InlineError from '@/components/ui/InlineError.vue'
import UiButton from '@/components/ui/UiButton.vue'
import type { AdminAssistantDecision } from '@/api/types'
import type { PanelMessage } from '@/stores/assistant'
import { formatDecimal, formatNumber } from '@/utils/format'
import { ADMIN_ASSISTANT, ASSISTANT } from '@/utils/labels'
import ActionProposalCard from './ActionProposalCard.vue'
import { adminRoute, linkGiven, parseMarkdown, type Block, type Inline } from './markdown'

/**
 * One message of the assistant's transcript (admin design §18.9). A question is a compact block on the right; an answer
 * is plain text on the left in the strict Markdown subset, rendered as VNodes (never as HTML), with its activity line
 * while it streams, then the tools it ran with links to what they read, and the caption in the test panel's tone. A
 * link is a link only to an admin route the conversation was given (the link guard, `routes`); any other admin path is
 * shown as its label, any other target as its label and target in text. A change the turn proposed is a card where the
 * turn ended, before the caption (§18.13).
 */
const props = withDefaults(defineProps<{ message: PanelMessage; routes: ReadonlySet<string>; touch?: boolean }>(), { touch: false })
const emit = defineEmits<{
  (e: 'ask-again', question: string): void
  (e: 'decide', actionId: string, decision: AdminAssistantDecision): void
}>()
const router = useRouter()

const answer = computed(() => (props.message.role === 'assistant' ? props.message : null))
const blocks = computed(() => (answer.value ? parseMarkdown(answer.value.text, answer.value.streaming) : []))

const LINK = 'underline underline-offset-2'

/**
 * An admin route the conversation was given as a RouterLink; another admin route as its label alone (an invented path is
 * noise); any other target, and every image, as its label and target in text. Reading `routes` here re-renders the
 * answer when a tool result adds a route.
 */
function link(label: string, href: string, image: boolean): VNodeChild {
  const to = image ? null : adminRoute(router, href)
  if (to) return linkGiven(href, props.routes) ? h(RouterLink, { to, class: LINK }, () => label || href) : label || href
  return label && label !== href ? `${label} (${href})` : href
}

function inline(nodes: Inline[]): VNodeChild[] {
  return nodes.map((n) => {
    switch (n.t) {
      case 'text': return n.v
      case 'code': return h('code', { class: 'rounded-[6px] bg-sunken px-1 py-px font-mono text-[0.92em]' }, n.v)
      case 'strong': return h('strong', { class: 'font-semibold' }, inline(n.c))
      case 'em': return h('em', inline(n.c))
      case 'link': return link(n.label, n.href, n.image)
    }
  })
}

const ALIGN = { left: 'text-left', center: 'text-center', right: 'text-right' } as const

function block(b: Block): VNode {
  switch (b.t) {
    case 'paragraph':
      return h('p', { class: 'my-2 first:mt-0 last:mb-0' }, b.lines.flatMap((line, i) => (i ? [h('br'), ...inline(line)] : inline(line))))
    case 'pre':
      return h('pre', { class: 'my-2 overflow-x-auto rounded-control bg-sunken p-3 font-mono text-small first:mt-0 last:mb-0' }, h('code', b.v))
    case 'list':
      return h(
        b.ordered ? 'ol' : 'ul',
        { class: ['my-2 grid gap-1 pl-5 first:mt-0 last:mb-0', b.ordered ? 'list-decimal' : 'list-disc'], start: b.ordered && b.start !== 1 ? b.start : undefined },
        b.items.map((item) => h('li', { class: 'pl-0.5' }, [...inline(item.content), ...item.children.map(block)])),
      )
    case 'table':
      // A wide table scrolls inside itself, never the panel; focusable so the keyboard can scroll it.
      return h('div', { class: 'my-3 overflow-x-auto first:mt-0 last:mb-0', tabindex: 0 }, h('table', { class: 'w-auto min-w-full text-small' }, [
        h('thead', h('tr', b.head.map((cell, c) => h('th', { scope: 'col', class: ['border-b border-border-strong px-2 py-1.5 align-bottom font-semibold first:pl-0', b.align[c] ? ALIGN[b.align[c]!] : ''] }, inline(cell))))),
        h('tbody', b.rows.map((row) => h('tr', row.map((cell, c) => h('td', { class: ['border-b border-border px-2 py-1.5 align-top first:pl-0', b.align[c] ? ALIGN[b.align[c]!] : ''] }, inline(cell)))))),
      ]))
  }
}

const Blocks: FunctionalComponent<{ blocks: Block[] }> = (p) => p.blocks.map(block)
Blocks.props = ['blocks']

const cost = (usd: number) => (usd > 0 && usd < 0.00005 ? ASSISTANT.costBelow(formatDecimal(0.0001, 4, 4)) : formatDecimal(usd, 4, 4))
/** Two lines in the test panel's words: the model, where it ran and the tokens; then the cost, when the turn has one. */
const caption = computed(() => {
  const done = answer.value?.done
  if (!done) return null
  return {
    run: ADMIN_ASSISTANT.caption(done.model, ADMIN_ASSISTANT.residency[done.residency] ?? done.residency, formatNumber((done.inputTokens ?? 0) + (done.outputTokens ?? 0))),
    cost: typeof done.costUsd === 'number' ? ASSISTANT.testCost(cost(done.costUsd), done.costEstimated) : null,
  }
})
</script>

<template>
  <div v-if="message.role === 'user'" class="flex justify-end" data-test="assistant-question">
    <h3 class="sr-only">{{ ADMIN_ASSISTANT.yourQuestion }}</h3>
    <p class="max-w-[85%] whitespace-pre-wrap break-words rounded-tile bg-surface px-3.5 py-2 shadow-1">{{ message.text }}</p>
  </div>

  <div v-else-if="answer" class="min-w-0" data-test="assistant-answer">
    <h3 class="sr-only">{{ ADMIN_ASSISTANT.answer }}</h3>
    <p v-if="answer.streaming" class="mb-2 flex items-center gap-2 text-small text-fg-3" data-test="assistant-activity">
      <AppIcon name="progress_activity" :size="16" class="motion-safe:animate-spin" />
      <span class="min-w-0 truncate">{{ answer.activity ?? ADMIN_ASSISTANT.working }}</span>
    </p>
    <div v-if="blocks.length" class="max-w-[66ch] break-words" data-test="assistant-text"><Blocks :blocks="blocks" /></div>

    <details v-if="answer.tools.length && !answer.streaming" class="group mt-3 text-small text-fg-3" data-test="assistant-tools">
      <summary
        class="inline-flex cursor-pointer list-none items-center gap-1 rounded-control pr-1 hover:text-fg [&::-webkit-details-marker]:hidden"
        :class="touch ? 'min-h-11' : 'min-h-6'"
      >
        <AppIcon name="chevron_right" :size="16" class="group-open:rotate-90" />{{ ADMIN_ASSISTANT.checked(answer.tools.length) }}
      </summary>
      <ul class="mt-1 grid gap-1.5 pl-5">
        <li v-for="tool in answer.tools" :key="tool.callId">
          <span>{{ tool.summary }}</span>
          <template v-for="(l, i) in tool.links" :key="i">
            <span>{{ i ? ', ' : ': ' }}</span>
            <RouterLink v-if="adminRoute(router, l.route)" :to="adminRoute(router, l.route)!" :class="LINK">{{ l.name }}</RouterLink>
            <span v-else>{{ l.name }}</span>
          </template>
        </li>
      </ul>
    </details>

    <ActionProposalCard
      v-if="answer.proposal"
      :proposal="answer.proposal"
      :touch="touch"
      @decide="(actionId, decision) => emit('decide', actionId, decision)"
      @ask-again="emit('ask-again', answer.question)"
    />

    <p v-if="answer.stopped" class="mt-2 text-small text-fg-3" data-test="assistant-stopped">{{ ADMIN_ASSISTANT.stopped }}</p>
    <InlineError v-if="answer.error" :message="answer.error" class="mt-3" data-test="assistant-error" />
    <div v-if="(answer.error || answer.stopped) && !answer.streaming" class="mt-2">
      <UiButton :size="touch ? 'lg' : 'sm'" icon="refresh" data-test="assistant-ask-again" @click="emit('ask-again', answer.question)">{{ ADMIN_ASSISTANT.askAgain }}</UiButton>
    </div>
    <div v-if="caption" class="mt-2 text-small text-fg-3" data-test="assistant-caption">
      <p>{{ caption.run }}</p>
      <p v-if="caption.cost">{{ caption.cost }}</p>
    </div>
  </div>
</template>
