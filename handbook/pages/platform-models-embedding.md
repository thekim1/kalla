---
title: Models, Embedding tab
kind: page
route: platform-models?tab=embedding
policy: admin
topics: [models, embedding, gateway]
also: [embedding profile, embedding model, vectors, dimensions, residency ceiling, canary, embedding canary, inbäddning, inbäddningar, inbäddningsprofil, inbäddningsprofiler, inbäddningsmodell, vektorer, dimensioner, kanariefågel, residens, takets residens, kan bara ändra residenstaket, testinbäddningen misslyckades, ingen inbäddningsprofil, sätta upp inbäddning]
since: 0.13.0
generated: false
---

# Models, Embedding tab

The *Embedding* tab of the *Models* page holds the embedding profiles, which decide how content and questions are
turned into vectors, and the embedding canary, which checks that the AI gateway still serves the same embedding model.

## What it is for

The *Embedding* tab is where a platform administrator sets up how the platform searches by meaning. Every document of
a knowledge base is cut into passages, and an embedding model in the AI gateway turns each passage, and later each
question, into a vector: a list of numbers that places texts of similar meaning close together. An embedding profile
names that model, the size of its vectors, the longest text it takes and the highest residency its calls may reach.

A new installation has no profile, and no knowledge base can be created until a platform administrator has created the
first one with *Create profile*. The first profile becomes the default that new knowledge bases use. A profile can be
changed freely until content is indexed with it; after that only its residency ceiling can change, because vectors made
by different models cannot be compared. A new model or size then needs a profile migration, which is not done on this
tab.

The *Embedding canary* card on the same tab is the only way to check that the gateway still answers with the same
model behind a profile's name. Run it after every change to the gateway's models. The *Models* tab beside *Embedding*
lists the gateway's models; [its own page](platform-models-list.md) describes it, and the *AI gateway* card above both
tabs.

## Who sees it

Only the *Platform administrator* role opens the *Models* page, and with it the *Embedding* tab. Each row of the table
is one role and what it gets.

| Role | On the Embedding tab |
|---|---|
| *Platform administrator* | Sees, creates and changes embedding profiles, and runs the embedding canary. |
| *Department administrator* | No menu entry; the page's address shows *No access*. |
| *Editor* | No menu entry; the page's address shows *No access*. |
| *Processing editor* | No menu entry; the page's address shows *No access*. |
| *Reviewer* | No menu entry; the page's address shows *No access*. |
| *Skill editor* | No menu entry; the page's address shows *No access*. |
| *Read access* | No menu entry; the page's address shows *No access*. |

*No access* says "Your role does not give access to this page. Contact the platform team if you need it." and offers
*Go to the overview*. [Roles and policies](../reference/roles-and-policies.md) lists the policies behind each role.

## What is on it

The *Embedding* tab shows two cards under the *AI gateway* card and the tabs: *Embedding profiles*, with the list of
profiles and *Create profile*, and *Embedding canary*, with the last check of each profile and *Check embedding canary*.
Each part has a section below.

### Embedding profiles

*Embedding profiles*, the first card of the *Embedding* tab, starts with a sentence on what a profile is and that every
save first tests the new values against the AI gateway. Under *Create profile* it lists the profiles, the default
first, then by name. While there is none it says "There is no embedding profile yet. Create one from the AI gateway’s
embedding model: knowledge bases can be created only after that." A card that cannot be read shows the error instead.
No profile is deleted on this tab.

### Create profile

*Create profile*, in the *Embedding profiles* card, opens the side panel *New embedding profile*. The button is the
page's main button while there is no profile yet. The panel says "Pick one of the AI gateway’s embedding models. Empty
fields come from the model. Creating runs one test embedding, which measures the size of the vectors and is kept as the
profile’s canary. The first profile is the default for new knowledge bases." Its fields are described in the next
sections. *Create profile* at the bottom creates the profile and shows "Embedding profile created"; *Cancel* and *Close*
(×) close the panel without creating anything.

### Name

*Name*, in the *New embedding profile* panel, is the profile's name, at most 100 characters. Left empty, it is the
model's name. A name another profile already has is refused with the message of
[already_exists](../reference/error-codes.md#already_exists). The name cannot be changed later.

### Gateway model

*Gateway model*, in the *New embedding profile* panel and the edit panel, picks one of the AI gateway's embedding
models from the model list on the *Models* tab. It is required. A model that does not run on the organisation's own
servers or in the EU, or is no embedding model, is refused with the message of
[settings_model_residency](../reference/error-codes.md#settings_model_residency).

### Send dimensions

*Send dimensions* is a switch, off by default. On, every embedding call asks the model for vectors of the size in
*Dimensions*, for a model that can shorten its vectors (the hint names text-embedding-3-large at 1024). Leave it off for
a model that cannot, such as BGE-M3.

### Dimensions

*Dimensions* is the size of each vector, from 1 to 4,000. When a profile is created it is needed only with *Send
dimensions*; otherwise the test embedding measures it. In the edit panel it must match what the model returns, or the
test fails.

### Max input tokens

*Max input tokens* is the longest text, in tokens, the model takes in one call, from 1 to 1,000,000. Left empty when a
profile is created, it is the model's context window as the *Models* tab lists it; when the model has no known context
window the field must be filled in, or the create is refused with the message of
[invalid_value](../reference/error-codes.md#invalid_value).

### Residency ceiling

*Residency ceiling*, a field of the profile panels and a column of the list, is the highest residency the profile's
embedding calls may reach: `OnPrem` (the organisation's own servers) or `Eu` (data centres in the EU), never outside the
EU. Left empty when a profile is created, it is the highest residency the model runs at, at most `Eu`. It is the one
field that can still change after content is indexed with the profile.

### Profile, Model and Dimensions columns

The *Profile* column of the *Embedding profiles* list shows the profile's name, with the badge *Default* on the profile
that new knowledge bases use. *Model* is the AI gateway's model the profile uses, and *Dimensions* the size of its
vectors.

### Default

*Default*, a badge beside a profile's name in the *Embedding profiles* list, marks the profile that new knowledge bases
are created with. The first profile created becomes the default; there is no button on the tab to make another profile
the default.

### Use

The *Use* column of the *Embedding profiles* list shows *In use by content* when at least one knowledge base has content
indexed with the profile, and *Not used yet* otherwise. A profile in use can change only its residency ceiling.

### Edit

*Edit*, at the end of each row of the *Embedding profiles* list, opens the side panel *Embedding profile* followed by
the profile's name, with *Gateway model*, *Dimensions*, *Send dimensions*, *Max input tokens* and *Residency ceiling*.
For a profile in use, the panel first says "Content is indexed with this profile, so only the residency ceiling can
change. A new model or size needs a profile migration.", and every field but *Residency ceiling* is greyed out.

*Save* runs a test embedding with the values in the form before it saves. A failed test refuses the save with the
message of [profile_test_failed](../reference/error-codes.md#profile_test_failed); select *Test* to see why in plain
words. For a profile in use the test must also give the same vectors as before, so a new ceiling cannot reach a
provider with another model. A change to the fixed fields of a profile in use is refused with
[profile_in_use](../reference/error-codes.md#profile_in_use), and a change someone saved meanwhile with
[concurrent_change](../reference/error-codes.md#concurrent_change). A saved change shows "Embedding profile saved".
Changing the model or size of an unused profile also clears what it had prepared for content.

### Test

*Test*, in the edit panel of an embedding profile, runs one embedding with the values as they are in the form; nothing
is saved. While it runs the button reads *Testing…*. The outcome shows under it in plain words: on success the model,
the number of dimensions and where it answered; on failure what went wrong and what to do, for example that the AI
gateway key of that residency may not use the model, or that the model returned another number of dimensions than the
profile has. A failed create in the *New embedding profile* panel shows the same words under the form.

### Embedding canary

*Embedding canary*, the second card of the *Embedding* tab, says "Checks that the AI gateway still serves the same
embedding model for each profile. It runs only when you start it; run it after every change to the gateway’s models."
It lists each active profile with *Profile*, *Similarity*, *Result* and *Checked*: how close the latest answer was to the
profile's recorded canary (1 is identical), the outcome, and when. Opening the tab only reads the last check; it calls
nothing. With no profile listed it says "No active embedding profile has a recorded canary."

### Result

*Result*, a column of the *Embedding canary* card, shows *Passed*; *Failed: embedding with this profile is stopped*;
*Not checked yet*; or *No canary recorded* for a profile whose canary the platform has not recorded yet (it records one
at its next read of the gateway's models). A failed check stops every job that embeds with the profile until a later
check passes. A check that could not run shows why, such as "The AI gateway could not be reached. Try again.", followed
by "Nothing was stored."

### Check embedding canary

*Check embedding canary*, at the top of the *Embedding canary* card, embeds each active profile's canary text once
through the AI gateway, compares the answer with the profile's recorded canary and stores the result. While it runs the
button reads *Checking…* and cannot be selected again; afterwards the list shows the new results and the notice "Canary
check done". It makes one gateway call per profile.

## What you can do here

The tasks below are done on the *Embedding* tab and need the *Platform administrator* role.

### Create the first embedding profile

Creating an embedding profile on the *Embedding* tab is needed before anyone can create a knowledge base.

1. Open *Models* under *Administration* in the side menu, then the *Embedding* tab.
2. Select *Create profile*. The side panel *New embedding profile* opens.
3. Choose the *Gateway model*. Leave the other fields empty to take them from the model.
4. If the model can shorten its vectors and should, turn on *Send dimensions* and type the size in *Dimensions*.
5. Select *Create profile*. The test embedding runs; the panel closes, "Embedding profile created" shows, and the
   profile is listed with *Default* when it is the first.
6. If the panel shows a failed test instead, change what it names, or ask the team that runs the AI gateway, and try
   again.

### Change a profile's residency ceiling

Changing the residency ceiling on the *Embedding* tab works also for a profile in use.

1. On the *Embedding* tab, select *Edit* on the profile's row. The side panel opens.
2. Choose the new *Residency ceiling*.
3. Select *Test*. The outcome shows under the button; if it failed, fix what it names before going on.
4. Select *Save*. The panel closes and "Embedding profile saved" shows.

### Check the embedding canary after a gateway change

Checking the embedding canary on the *Embedding* tab finds out whether the AI gateway now answers with another model.

1. On the *Embedding* tab, select *Check embedding canary*. The button reads *Checking…*.
2. Wait for "Canary check done". Each profile shows its *Similarity*, *Result* and *Checked*.
3. If a profile shows *Failed: embedding with this profile is stopped*, ask the team that runs the AI gateway what
   changed behind the model's name. Once the model is back, run the check again; the stopped jobs continue when it
   passes.

## When something looks wrong

The questions below are the ones people ask about the *Embedding* tab.

### Why can I only change the residency ceiling?

Only the residency ceiling of an embedding profile can change on the *Embedding* tab once the profile shows *In use by
content*: content is indexed with vectors from its model and size, and vectors from another model cannot be searched
together with them. The other fields are greyed out in the edit panel, and the admin API refuses a change to them with
the message of [profile_in_use](../reference/error-codes.md#profile_in_use). A new model or size needs a profile
migration, which the platform team plans; create a new profile only for new knowledge bases.

### Why was the profile not saved because the test embedding failed?

"The profile was not saved because the test embedding failed" on the *Embedding* tab means the AI gateway did not give
a usable answer for the values in the form ([profile_test_failed](../reference/error-codes.md#profile_test_failed)).
Select *Test* in the edit panel to see the reason in plain words. Common reasons are a key that may not use the model at
that residency, no provider for the model at or below the ceiling, and a number of dimensions that does not match what
the model returns. For a profile in use, the reason can also be that the model now gives other vectors than before: then
the gateway serves another model under the same name, and the team that runs it should be asked.

### Why does creating a knowledge base say there is no embedding profile?

Creating a knowledge base needs an embedding profile, and a new installation has none
([no_embedding_profile](../reference/error-codes.md#no_embedding_profile)). A platform administrator creates
the first one on the *Embedding* tab with *Create profile*, as in the task above; it becomes the default for new
knowledge bases.

## Related

- [Models, Models tab](platform-models-list.md): the gateway's models and the *AI gateway* card.
- [Knowledge bases](collections.md): creating a knowledge base, which needs an embedding profile.
- [Error codes and messages](../reference/error-codes.md).
- [Roles and policies](../reference/roles-and-policies.md).
- [Runbook](../../docs/runbook.md): what to do when the embedding canary fails.
