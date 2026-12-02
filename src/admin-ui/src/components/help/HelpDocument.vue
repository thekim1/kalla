<script setup lang="ts">
import { h, type FunctionalComponent, type VNode, type VNodeChild } from 'vue'
import { RouterLink, useRouter } from 'vue-router'
import type { HandbookFile } from '@/api/types'
import { adminRoute, parseInline, type DocumentBlock, type Inline } from '@/components/assistant/markdown'
import { helpImage, helpLocation, helpTarget } from '@/utils/help'

/**
 * A handbook page's body in Help (admin design §19.4): the panel's Markdown subset as a document, rendered as VNodes, never
 * as HTML, so raw HTML in a page stays text. Headings keep their anchors as ids (`/help/<page>#<section>`, the router's
 * focusSection moves there). A link to another handbook page stays inside Help, a link to an admin route is a link when the
 * router knows it, a web address is an ordinary link; any other target shows its label only. An image is shown only when
 * it is a file the bundle lists, else its text.
 */
const props = defineProps<{ blocks: DocumentBlock[]; file: HandbookFile; files: readonly HandbookFile[] }>()
const router = useRouter()

const LINK = 'underline underline-offset-2'

function link(label: string, href: string, image: boolean): VNodeChild {
  if (image) {
    const src = helpImage(href, props.file, props.files)
    return src ? h('img', { src, alt: label, loading: 'lazy', class: 'my-2 inline-block h-auto max-w-full rounded-control' }) : label
  }
  const text = label ? inline(parseInline(label)) : href
  const target = helpTarget(href, props.file, props.files)
  switch (target.t) {
    case 'page': return h(RouterLink, { to: target.to, class: LINK }, () => text)
    case 'section': return h(RouterLink, { to: helpLocation(props.file.path, target.hash), class: LINK }, () => text)
    case 'admin': {
      const to = adminRoute(router, target.path)
      return to ? h(RouterLink, { to, class: LINK }, () => text) : text
    }
    case 'web': return h('a', { href: target.href, rel: 'noopener noreferrer', class: LINK }, text)
    case 'text': return text
  }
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
// The page's title is its h1 (the page header); a heading of the body is h2 at least, so the outline has one h1.
const HEADING_CLASS: Record<number, string> = { 2: 'mt-8 mb-3 text-title-3', 3: 'mt-6 mb-2 text-heading', 4: 'mt-5 mb-2 font-semibold', 5: 'mt-4 mb-1 font-semibold', 6: 'mt-4 mb-1 font-semibold' }

function block(b: DocumentBlock): VNode {
  switch (b.t) {
    case 'heading': {
      const level = Math.min(Math.max(b.level, 2), 6)
      return h(`h${level}`, { id: b.id, class: ['scroll-mt-6 first:mt-0', HEADING_CLASS[level]] }, inline(b.c))
    }
    case 'paragraph':
      return h('p', { class: 'my-3 first:mt-0 last:mb-0' }, b.lines.flatMap((line, i) => (i ? [' ', ...inline(line)] : inline(line))))
    case 'pre':
      // A long line scrolls inside the block, never the page; focusable so the keyboard can scroll it.
      return h('pre', { class: 'my-3 overflow-x-auto rounded-control bg-sunken p-3 font-mono text-small first:mt-0 last:mb-0', tabindex: 0 }, h('code', b.v))
    case 'list':
      return h(
        b.ordered ? 'ol' : 'ul',
        { class: ['my-3 grid gap-1.5 pl-5 first:mt-0 last:mb-0', b.ordered ? 'list-decimal' : 'list-disc'], start: b.ordered && b.start !== 1 ? b.start : undefined },
        b.items.map((item) => h('li', { class: 'pl-0.5' }, [...inline(item.content), ...item.children.map(block)])),
      )
    case 'table':
      return h('div', { class: 'my-4 overflow-x-auto first:mt-0 last:mb-0', tabindex: 0 }, h('table', { class: 'w-auto min-w-full text-small' }, [
        h('thead', h('tr', b.head.map((cell, c) => h('th', { scope: 'col', class: ['border-b border-border-strong px-2 py-1.5 align-bottom font-semibold first:pl-0', b.align[c] ? ALIGN[b.align[c]!] : ''] }, inline(cell))))),
        h('tbody', b.rows.map((row) => h('tr', row.map((cell, c) => h('td', { class: ['border-b border-border px-2 py-1.5 align-top first:pl-0', b.align[c] ? ALIGN[b.align[c]!] : ''] }, inline(cell)))))),
      ]))
    case 'quote':
      return h('blockquote', { class: 'my-3 border-l-2 border-border-strong pl-4 text-fg-2 first:mt-0 last:mb-0' }, b.blocks.map(block))
    case 'rule':
      return h('hr', { class: 'my-6 border-border' })
  }
}

const Blocks: FunctionalComponent<{ blocks: DocumentBlock[] }> = (p) => p.blocks.map(block)
Blocks.props = ['blocks']
</script>

<template>
  <!-- 24 px lines: a reading measure, and a link in a sentence that wraps keeps a 24 px target spacing to the line under it
       (WCAG 2.5.8, as the accessibility spec measures it). -->
  <div class="min-w-0 break-words leading-6" data-test="help-document"><Blocks :blocks="blocks" /></div>
</template>
