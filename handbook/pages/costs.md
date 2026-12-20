---
title: Costs
kind: page
route: costs
policy: manage
topics: [costs, usage]
also: [cost, spending, charging, internal charging, cost report, CSV, export, estimate, gateway cost, US dollars, kostnad, kostnader, kostnadsrapport, kostnadsuppföljning, internfakturering, debitering, fakturering, utgifter, förvaltning, exportera, uppskattad kostnad, perioden är för lång, kostnaderna skiljer sig från gatewayen, kostnaden hamnar på gamla förvaltningen, kostnader saknas i menyn]
since: 0.13.0
generated: false
---

# Costs

The *Costs* page, under *Follow-up* in the side menu, shows what the model calls of each assistant and knowledge base
cost, per department, for a period you choose, and downloads the same figures as a CSV file.

## What it is for

The *Costs* page answers what the platform's assistants and knowledge bases cost a department: which ones cost the
most, which steps the money went to, and how much of it the AI gateway reported against how much is estimated. An
assistant's cost is the model calls of answering its questions, its test panel and its test questions. A knowledge
base's cost is the model calls of indexing its documents and of its evaluations.

The page is for following up and for internal charging. It is reporting only: nothing on it sets a budget, a limit or a
stop. A budget belongs to the gateway key that an assistant or knowledge base runs as, and is set in the AI gateway.
The AI gateway's own usage report is the record for charging, because it also counts retries and fallbacks that the
platform never sees; the line under the tables says so.

The figures are counted per day in Swedish time. One assistant's cost by step, by app and by how the answers went is on
the assistant's *Usage* tab. One knowledge base's cost is on its *Overview* tab, whose *Open the Costs page* link opens
the *Costs* page filtered to the knowledge base's department.

## Who sees it

The *Costs* page is for the two administrator roles. Each row of the table is one role and what it sees.

| Role | On the Costs page |
|---|---|
| *Platform administrator* | The costs of every department, and *Export*. |
| *Department administrator* | The costs of the administrator's own departments, and *Export*. |
| *Editor* | No *Costs* entry in the menu; the page's address shows *No access*. |
| *Processing editor* | No *Costs* entry in the menu; the page's address shows *No access*. |
| *Skill editor* | No *Costs* entry in the menu; the page's address shows *No access*. |
| *Reviewer* | No *Costs* entry in the menu; the page's address shows *No access*. |
| *Read access* | No *Costs* entry in the menu; the page's address shows *No access*. |

Nothing on the *Costs* page changes anything: the filters only choose what is shown. A knowledge base's cost shows only
under the department that owns it, never under a department it is shared with. The roles without the page still see an
assistant's cost on its *Usage* tab. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind
each role.

## What is on it

The *Costs* page shows, from the top: *Export* in the header, one row of filters with the number of assistants and
knowledge bases found at its end, one card per department with a table of its assistants and knowledge bases, and the
notes under the cards. Each part has a section below.

### Period

*Period*, the first filter on the *Costs* page, chooses the days the page counts: *Last 30 days*, the default,
*Last 7 days*, *This month* (from the first of the month to today) or *Custom…*. The first three end today, and the
days are Swedish days. *Custom…* adds the date fields *From* and *To*; both days are included. With *From* empty the
period is the 30 days up to *To*, and with *To* empty it ends today. A range typed backwards is read forwards.

The page reads the figures by calendar month, so a period can cover at most 36 calendar months. A longer one shows the
message of [period_too_long](../reference/error-codes.md#period_too_long), "The period is too long: at most 400 days by
day, or 36 months by month.", with *Try again*, until a shorter period is chosen. The chosen period is kept in the
page's address, so a link to the page opens it with the same filters.

### Department

*Department*, a filter on the *Costs* page, narrows the page to one department. The default is *All departments*: every
department the user sees, which is every department for a *Platform administrator* and the administrator's own
departments for a *Department administrator*. Only those departments are offered.

A row's department is the department the assistant or knowledge base belonged to when the call was made. An assistant
or knowledge base moved to another department therefore leaves its earlier cost with the department that had it, and
only its cost from the move on shows under the new one. A link whose department is not one the user sees shows the
message of [not_found](../reference/error-codes.md#not_found).

### Kind

*Kind*, a filter on the *Costs* page, chooses what the tables list: *Assistants and knowledge bases*, the default,
*Assistants* or *Knowledge bases*. The department totals and *Export* follow the choice, so with *Assistants* chosen
the totals are what the assistants cost.

An assistant's searches count under the assistant, also when the knowledge base it searches belongs to another
department: the query embeddings and the reranking of its questions are part of the assistant's cost. A knowledge
base's cost is its indexing, previews and evaluations.

### Clear filters

*Clear filters*, at the end of the filter row on the *Costs* page, appears only while a filter differs from its
default. It sets *Period* back to *Last 30 days*, *Department* to *All departments* and *Kind* to
*Assistants and knowledge bases*, and the page shows those figures at once. The button then disappears and the first
filter has the focus. It is offered to every role that opens the page.

### The number found

The text at the end of the filter row on the *Costs* page counts the assistants and knowledge bases that the department
cards list for the chosen filters, such as "1 assistant or knowledge base" or "12 assistants and knowledge bases". It
counts the rows of every card together, and only those that had model calls in the period.

### Department cards

Each card on the *Costs* page is one department, named in its title, with the department's total cost on the right of
the title. The department that cost the most comes first. A department without model calls in the period has no card.

The card's table has one row per assistant or knowledge base, the most expensive first, and its last row,
*Total for* followed by the department's name, sums the department. When more than one department is shown, a line
*Total* under the cards sums them all. All amounts are in US dollars, as the AI gateway reports them.

### Assistant or knowledge base

*Assistant or knowledge base*, the first column of a department card on the *Costs* page, names the assistant or
knowledge base. An assistant or knowledge base that has been deleted since shows its id followed by "(deleted)", so its
cost stays visible.

Select a name to show the steps of that row: one line under it for each step of its cost, such as *Answer*, *Condense*,
*Query embedding*, *Rerank*, *Assistant test*, *Indexing*, *Test question generation* or *Answer judging*, each with
the same columns. The test panel's calls and the test questions' answers are part of an assistant's cost and show in
its steps. Select the name again to hide the steps.

### Kind column

*Kind*, the second column of a department card on the *Costs* page, says whether the row is an *Assistant* or a
*Knowledge base*. The *Kind* filter above the cards chooses which of the two are listed.

### Calls

*Calls*, a column of a department card on the *Costs* page, counts the model calls of the row in the period. A call is
counted when the AI gateway answered it; a call that failed costs nothing and is not counted. A row can have calls and
a cost of 0,00 US$ when the gateway reported no cost and the model list has no price for the model.

### From the AI gateway, Estimated and Total

*From the AI gateway*, *Estimated* and *Total* are the cost columns of a department card on the *Costs* page.
*From the AI gateway* is the cost the gateway reported with each call. *Estimated* is the cost of the calls that came
back without one, priced from the model list's prices and the token counts. *Total* is the two together, and the rows
are sorted by it.

The two parts are never mixed, because the gateway's figure is the one used for charging and an estimate can be off when
the model list's prices are not up to date. The table shows neither tokens nor apps; the CSV of *Export* does.

### Notes under the tables

The notes under the department cards on the *Costs* page explain the figures. "Estimated: … calls had no cost from the
gateway and are priced from the model list." appears when some calls in the period were estimated, with their number.
"The gateway’s figures are the record for internal charging; they also count retries and fallbacks." is always shown:
the gateway's usage report decides what is charged, and its figures are usually a little higher.

### No model calls in this period

"No model calls in this period." is what the *Costs* page shows instead of the department cards when no assistant or
knowledge base of the chosen departments and kind had a model call in the period. The count at the end of the filter
row then says "0 assistants and knowledge bases". A longer *Period*, *All departments* or
*Assistants and knowledge bases* may show some.

When the figures cannot be read, the page shows the error's message with *Try again* instead, which reads them again.

### Export

*Export*, in the header of the *Costs* page, downloads the costs as a CSV file with the page's filters: the same period,
department and kind. *By day* gives one row per day, *By month* one row per calendar month. A period longer than 400
days downloads by month only: *By day* is then hidden, with the line "Ranges over 400 days download by month." under the
header. A period over 36 calendar months cannot be exported at all: *Export* is hidden, and the line reads "Ranges over
36 months cannot be exported."

The file has one row per period, department, assistant or knowledge base, step and app, separated by semicolons, with
English column names: `period`, `department`, `kind`, `object`, `step`, `client`, `calls`, the token counts, `cost_usd`,
`estimated_cost_usd` and `estimated_calls`. Amounts have a decimal comma, a month is written as year and month, and the
app is empty for knowledge bases. The test panel's calls have the app `admin-console`. Downloading changes nothing and
is not logged, because the file holds no conversation content.

## What you can do here

The tasks below are done on the *Costs* page, by a *Platform administrator* or a *Department administrator*.

### See what each assistant cost last month

Reading last month's costs on the *Costs* page takes a custom period.

1. Select *Costs* under *Follow-up* in the side menu. The page shows the last 30 days.
2. Choose *Custom…* in *Period*. The fields *From* and *To* appear.
3. Enter the first day of last month in *From* and its last day in *To*. The cards show that month.
4. Choose *Assistants* in *Kind*. The cards list only assistants, the most expensive first.
5. Select an assistant's name to see which steps its cost came from. Select it again to hide them.

### Download the costs for internal charging

The CSV from the *Costs* page holds the same figures as the page, split by day or month, step and app.

1. Choose the period in *Period*, and a department in *Department* if the file is for one department only.
2. Select *By month* under *Export* in the header. The browser downloads the file.
3. Open the file in a spreadsheet as semicolon-separated text with a decimal comma.
4. Compare it with the AI gateway's usage report for the same keys and days before charging: the gateway's report is
   the record.

## When something looks wrong

The questions below are the ones people ask about the *Costs* page.

### Why does Costs say the period is too long?

"The period is too long: at most 400 days by day, or 36 months by month." means the *Period* on the *Costs* page covers
more than 36 calendar months ([period_too_long](../reference/error-codes.md#period_too_long)). The page reads the
figures by month, and the stored daily figures go back about three years. Choose a later *From* date under *Custom…*,
and the cards come back. *Export* has the same limits: *By day* is hidden over 400 days, and over 36 months *Export* is
hidden as well.

### Why do the costs differ from the AI gateway's?

The *Costs* page and the AI gateway's usage report never agree to the cent, and the gateway's figure is the one that
counts for charging. The usual reasons are:

- The gateway counts calls the platform never sees answered: retries, fallbacks inside the gateway and calls the
  platform gave up on.
- *Estimated* amounts use the model list's prices, which may differ from the gateway's.
- Some calls run without an assistant or knowledge base, such as the platform's own checks, so they are in the
  gateway's report and not on the *Costs* page.
- The gateway reports per key, and several assistants and knowledge bases can share one key.

Compare the same key, the same days and both cost columns together. The operations page on costs lists every reason
in detail.

### Why is a knowledge base we use not on our Costs page?

A knowledge base shows on the *Costs* page only under the department that owns it. When your assistant searches a
knowledge base that another department shared with you, the knowledge base's indexing and evaluations are the owning
department's cost, and only the owning department sees them. Your assistant's own searches in it, the query embeddings
and the reranking, are part of your assistant's cost and show under the assistant.

### Why is an assistant's cost under its old department?

The *Costs* page puts each day's cost under the department the assistant or knowledge base belonged to that day. After
a *Change department*, the cost from before the move stays with the old department, and only the new calls count under
the new one. Choose *All departments* in *Department*, or the old department, to see the earlier cost; a
*Department administrator* sees it only when the old department is one of the administrator's own.

### Why is Costs missing from the menu?

*Costs* is in the side menu only for the *Platform administrator* and *Department administrator* roles. Every other
role gets the *No access* page with *Go to the overview* when it opens the page's address. An assistant's cost can
still be read by every role on the assistant's *Usage* tab.

## Related

- [Assistant, Usage tab](assistant-usage.md): one assistant's cost by step, app and outcome.
- [Knowledge base, Overview tab](collection-overview.md): one knowledge base's cost, with *Open the Costs page*.
- [Assistant, Build tab](assistant-build.md): the assistant's AI gateway key, which its cost is charged to.
- [Feedback](feedback.md): the ratings of the answers.
- [Costs, the operations page](../../docs/costs.md): reading the platform's cost beside the gateway's.
- [Error codes and messages](../reference/error-codes.md).
- [Roles and policies](../reference/roles-and-policies.md).
