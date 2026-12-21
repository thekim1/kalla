- **Old audit entries are removed** (#1601): from the first night after the upgrade, audit log entries older than
  *Audit log kept (days)* under *Settings* → *Retention* (730 days unless changed) are deleted, with the records of tool
  calls and of changed tool definitions of the same age. To keep every entry, empty the setting before the upgrade.
  The database grant the nightly job needs comes with the migration service's role script, which runs at every start:
  nothing to run by hand.
