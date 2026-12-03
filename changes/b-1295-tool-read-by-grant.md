- **Tool definitions readable by granted departments only** (#1295): the admin API's tool-server reads (the server list
  and detail, `/api/tools`, a tool's grants, `/api/tool-definitions/{id}`) show a caller the tools granted to one of
  its departments (a grant or *all departments*), and only their pinned definitions. Platform admins and a server's
  listed system owners read every tool, with the server's URL, owners, instructions, approvers and pending
  definitions; anyone else gets 404 for what is not granted to them.
