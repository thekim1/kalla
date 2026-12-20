- **The admin assistant's handbook search puts the open tab's page first** (#1551): when the page the user has open
  shows a tab with its own handbook page, `search_handbook` returns that page's sections before the others, still in
  one search with one embedding call. Help's search box keeps the query's order.
