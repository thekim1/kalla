- **The tool drift leader's writes have an advisory lock key of their own** (#1613): it shared the handbook sync's, so
  each could hold up the other. A test keeps every key distinct.
