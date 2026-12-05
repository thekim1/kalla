- **The handbook search turns on** in a deployment that never saved *Search the handbook* (*Settings → Admin
  assistant*): after the upgrade the admin assistant searches the handbook, and Help has a search box, once the
  handbook is indexed. A deployment that saved it off keeps it off. Each search makes one embedding call through the
  gateway on the handbook's embedding profile. To keep it off, switch it off there and save.
