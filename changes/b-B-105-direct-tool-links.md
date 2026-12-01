- **Direct tool links on assistants** (B-105): an assistant version links approved tools directly, without a skill
  (`AssistantVersions.Tools`, `[{ toolId }]`, at most 20; migration `AssistantDirectTools`, also on the view
  `PublishedAssistantVersions`). `PUT /api/assistants/{id}/draft` takes `tools: [{ toolId }]` (absent keeps the links;
  more than 20 refused as `too_many_tools`); V12 warns on save and refuses on publish a tool that is not active, not
  allowed or not granted to the assistant's department (`tool_not_granted`), and V5, V6, V13 (`lethal_trifecta`,
  naming the tool) and V14 now consider the direct tools with the skills' tools. A direct link alone makes the
  assistant use tools (`usesTools`, the agent mode); the tool policy lets a direct link pass layers 2 and 3, listing a
  tool linked both directly and through a skill once. Versions, the diff (`toolsAdded`, `toolsRemoved`), restore and
  the next draft carry the links, and a copy keeps the tools granted to the target department.
