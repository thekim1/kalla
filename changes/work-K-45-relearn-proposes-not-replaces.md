- **Site profiles:** a website's profile that a platform admin edited by hand is never replaced by itself when Källa
  learns the website again; the learned profile waits as a proposal. So does one that would change how pages are told
  apart or which files are fetched, and the proposal says why it waits. What the sample pages cannot show (the ignored
  parameters, excluded file types and `lastmod` setting of the profile in use, and its rule for page identity when too
  few pages answered to check it) is kept. Learning needs at least ten different pages of the website read within its
  time limit: with fewer, or when it fails, the website keeps the profile or preset it has and the next try waits a
  week; a website without a profile is then listed under *Settings → Site profiles* with none yet, where its first
  profile can be saved. The run that set a new learning off records its outcome in its report.
