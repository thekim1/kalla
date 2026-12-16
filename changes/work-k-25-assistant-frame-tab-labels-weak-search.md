- **The admin assistant looks in the open tab's handbook page first** (#1314): the page context carries the page's tab
  (`?tab=…`, no other query value), and the frame names that tab's handbook file first; a tab with no handbook file is
  ignored. The frame also tells the model to name buttons, tabs, fields and roles exactly as the admin UI shows them,
  in English, also in a Swedish answer and when the user wrote the name in Swedish, to say it is not sure after a weak
  handbook search (`found` false), and to say first what the handbook doesn't cover when it covers only part of a
  question.
