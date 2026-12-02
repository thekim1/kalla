- **Design:** the handbook's knowledge base has no department (a null `DepartmentId`); the agent loop keeps a floor of
  2,000 output tokens for the final answer and gives every step the answer length its cost limit leaves, with no
  fixed 1,024-token step limit (tools design §6.5, §6.9; user, 2026-12-02).
