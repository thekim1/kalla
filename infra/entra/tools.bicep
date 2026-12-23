// Approval package 2, the tool registrations (plans/identity/design.md §12.1; tools design §4.6, §8.1, §8.3): the tool
// hub's identity kalla-tools, which asks for client-credentials tokens with a certificate (private_key_jwt), and per hosted
// MCP server a registration kalla-mcp-<name> whose app role Tools.Invoke only kalla-tools holds. The assignment of that
// role to kalla-tools is a manual step (README.md), as the deployer has no AppRoleAssignment.ReadWrite.All. Applied only
// with main.bicep's includeTools, once a tenant exists.
extension microsoftGraphV1

@description('kalla-tools\' certificate: the base64 DER of its public certificate (the private key stays in kalla-tools-entra.pfx).')
param toolsCertificate string

@description('When the certificate starts to be valid (ISO 8601).')
param toolsCertificateStart string

@description('When the certificate expires (ISO 8601); kalla-api and kalla-admin warn 30 days ahead and refuse within 7.')
param toolsCertificateEnd string

@description('The hosted MCP servers, each a registration kalla-mcp-<name>.')
param mcpServers string[] = ['kommun', 'evenemang']

param ownerIds string[]

resource toolsApp 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: 'kalla-tools'
  displayName: 'Umeå kommun – Källa tool hub'
  signInAudience: 'AzureADMyOrg'
  // Client credentials only: no redirect URI, no delegated permission, no secret.
  keyCredentials: [
    {
      displayName: 'kalla-tools-entra'
      type: 'AsymmetricX509Cert'
      usage: 'Verify'
      key: toolsCertificate
      startDateTime: toolsCertificateStart
      endDateTime: toolsCertificateEnd
    }
  ]
  owners: {
    relationships: ownerIds
  }
}

resource toolsServicePrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: toolsApp.appId
  owners: {
    relationships: ownerIds
  }
}

// The role id derives from the server's name, so it never changes once assigned.
resource serverApps 'Microsoft.Graph/applications@v1.0' = [
  for name in mcpServers: {
    uniqueName: 'kalla-mcp-${name}'
    displayName: 'Umeå kommun – Källa MCP server ${name}'
    signInAudience: 'AzureADMyOrg'
    identifierUris: ['api://kalla-mcp-${name}']
    api: {
      // v2 tokens: aud is the application id (KALLA_MCP_<NAME>_AUDIENCE), the issuer the authority's v2.0 one.
      requestedAccessTokenVersion: 2
    }
    appRoles: [
      {
        id: guid('kalla-mcp-${name}', 'Tools.Invoke')
        value: 'Tools.Invoke'
        displayName: 'Invoke tools'
        description: 'Call this hosted MCP server\'s tools; assigned only to kalla-tools.'
        allowedMemberTypes: ['Application']
        isEnabled: true
      }
    ]
    owners: {
      relationships: ownerIds
    }
  }
]

resource serverServicePrincipals 'Microsoft.Graph/servicePrincipals@v1.0' = [
  for (name, i) in mcpServers: {
    appId: serverApps[i].appId
    // Only an assigned application gets a token for it.
    appRoleAssignmentRequired: true
    owners: {
      relationships: ownerIds
    }
  }
]

output toolsAppId string = toolsApp.appId
output toolsServicePrincipalId string = toolsServicePrincipal.id
output mcpServers array = [
  for (name, i) in mcpServers: {
    name: name
    appId: serverApps[i].appId
    servicePrincipalId: serverServicePrincipals[i].id
    toolsInvokeRoleId: guid('kalla-mcp-${name}', 'Tools.Invoke')
  }
]
