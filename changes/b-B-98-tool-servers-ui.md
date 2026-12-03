- **Tool servers in the admin UI** (B-98): a *Tool servers* page under Build (platform and department admins, skill
  editors) lists the servers, and a platform admin registers one. A server's page, open to every role so that a listed
  system owner can reach it, has the connection test, discovery and **Check now**. Its tools table shows each tool's
  state, kind and access. The definition drawer shows what the model reads, the heuristic warnings and the diff against
  the approved definition after drift, and takes the platform admin's approval (with the read-only confirmation) or the
  system owner's. A second approval by the same person is refused in the drawer's own words. Withdrawing an approval
  names the assistants that lose the tool. The access drawer allows the tool, grants and revokes departments and sets
  the rate limits. System owners upload planned changes, and platform admins see what the tool hub observed.
- **Tools on the assistant page** (B-98): the Build tab links and unlinks tools directly (active, allowed and granted to
  the assistant's department, at most 20). It also shows the agent loop's limits (tool calls, seconds, cost, calls at
  the same time), up to the defaults or, for a platform admin, up to the hard caps; they are saved with the draft.
- **Home's tool items** (B-98): *Needs attention* raises a tool turned off by drift (`tool_drift`) and the definitions
  waiting for an approval the person can still give (`tool_approvals`), for platform admins and the server's system
  owners, and links each to the tool server.
