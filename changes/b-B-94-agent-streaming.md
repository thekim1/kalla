- **An assistant's answer streams while it uses tools** (B-94, part 2): the answer of an assistant that uses tools
  starts streaming as soon as the first model call is checked. Open WebUI shows a status line for each tool call (a
  fixed text per built-in, the tool's approved title for a server tool), other clients get none, and a silent run
  sends a `: ping` comment every 10 seconds (`Chat:AgentKeepAlive`). Text a step writes before it calls a tool is held
  back and not shown unless it runs past 200 characters (tools design §6.7).
