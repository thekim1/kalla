- **The admin assistant knows the tab you are on, the first one too** (#1542): the page context sends the tab the
  page shows, as the page header registers it for *Help*, instead of the address's `tab` value. An assistant's
  *Build*, a knowledge base's *Overview*, a skill's *Draft* and the first tab of *Platform → Clients* now put their
  handbook file first; a skill's reader whose address says *Draft* sends *Versions*. A shared knowledge base opened at
  a tab it does not have shows *Overview*, and *Help* opens *Overview*.
