import type { NavItem } from '@/router/nav'
import { NAV_KEYWORDS, PAGE, PLATFORM } from '@/utils/labels'
import { rolesFor } from '@/utils/permissions'
import { SETTINGS_PAGE_SECTIONS } from './settingsPage'

/** The platform pages in the side menu's Platform group (admin design §5.10), before Organisation and the Audit log; Health beside Models (K-1). */
export const platformNavItems: NavItem[] = [
  {
    name: 'platform-clients',
    label: PAGE.appsAndKeys.title,
    icon: 'apps',
    description: PAGE.appsAndKeys.description,
    keywords: [...(PLATFORM.resources.clients.keywords ?? [])],
    roles: rolesFor('admin'),
  },
  {
    name: 'platform-models',
    label: PAGE.models.title,
    // The Map keeps `hub` (admin design §5.2).
    icon: 'memory',
    description: PAGE.models.description,
    keywords: [...NAV_KEYWORDS.models],
    roles: rolesFor('admin'),
  },
  {
    // Platform → Health (proposal health-page; K-1). `check_circle` is in the self-hosted icon subset (subset-icons.py).
    name: 'platform-health',
    label: PAGE.health.title,
    icon: 'check_circle',
    description: PAGE.health.description,
    keywords: [...NAV_KEYWORDS.health],
    roles: rolesFor('admin'),
  },
  {
    name: 'platform-settings',
    label: PAGE.settings.title,
    icon: 'tune',
    description: PAGE.settings.description,
    keywords: [...NAV_KEYWORDS.settings],
    // Each section is found by its name.
    sections: SETTINGS_PAGE_SECTIONS.map((s) => ({ label: s.label, to: { name: 'platform-settings', params: { section: s.id } } })),
    roles: rolesFor('admin'),
  },
]
