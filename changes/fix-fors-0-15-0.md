- **On Fors 0.15.0**: the Portainer stack pins the gateway's 0.15.0 images (the GDM AI provider, .NET 10.0.16 for four
  high runtime and ASP.NET Core advisories, trace sampling at a tenth by default). The stack's proxy lets requests to
  the gateway be up to 100 MB (was 52 MB), for GDM's document conversion. The gateway's integration contract is
  unchanged.
