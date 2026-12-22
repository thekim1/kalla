- **Old quarantined files are removed** (#1636): in the first night after the upgrade every file the malware scan held
  back whose *Deleted on* date has passed (30 days after it was found, unless changed) leaves the source's quarantine
  list, and its stored copy is purged after *Deleted files kept (days)*. Note what you need from the list (*Held and
  quarantined* on the source's page) before the upgrade.
