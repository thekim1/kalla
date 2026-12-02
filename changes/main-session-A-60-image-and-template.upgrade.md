- **Building the admin image from a clone has one more step** (`docs/production-setup.md`, *From a clone*): write
  the handbook's bundle with `python3 -I scripts/handbook/generate.py --bundle src/Kalla.AdminApi/obj/handbook
  --version <version>` before `dotnet publish … -p:PublishAdminUi=true`; the publish stops with a message without
  it. Released images need nothing.
