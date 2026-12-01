- **Shared tool-calling parts for the agent loops** (#1203): `GatewayChatClient.OpenToolStepAsync` and
  `ReadToolStepAsync` make a streamed chat call with function tools (`tools`, `tool_choice`, assistant `tool_calls` and
  `tool` messages, `x-fors-step` as given, `x-fors-run-id`, `x-fors-session`) and surface the call fragments;
  `ToolCallStreamParser` puts them together into calls and reports malformed arguments per call; `ResultNormaliser`
  (`Kalla.Tools`) normalises, neutralises, cuts and wraps a tool result as `<tool_result>`; `RepeatedToolCalls` finds
  the third identical call; security event 5014 `rag.content.tag_neutralised` is defined for the loops to raise. The
  RAG answer path sends the same bytes as before. FakeGateway answers a call that offers tools with scripted tool modes
  (`fake-tools:<mode>` in the question, or a script under `FakeGateway:ChatScripts:<step family>`) and, without one, a
  small demo answer.
