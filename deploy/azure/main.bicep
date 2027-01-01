// Everything the HelpDesk needs in Azure: a small server with a fixed address, a SQL database only that server can reach,
// and a private storage account for backups. See deploy/README.md for how to run it.

@description('Azure region. Everything is created here.')
param location string = resourceGroup().location

@description('First part of the free address: <dnsLabel>.<region>.cloudapp.azure.com. Lower-case letters, digits and hyphens.')
@minLength(3)
@maxLength(40)
param dnsLabel string

@description('The only address that may use SSH, for example 203.0.113.7/32.')
param adminAddress string

@description('Your public SSH key (the line in the .pub file).')
param sshPublicKey string

@description('Administrator password of the SQL server: 12 or more characters with upper case, lower case, a digit and _ or !')
@secure()
@minLength(12)
@maxLength(128)
param sqlAdminPassword string

@description('Size of the server. The default is one of the sizes with free hours.')
param vmSize string = 'Standard_B2ats_v2'

var suffix = uniqueString(resourceGroup().id)
var adminUser = 'azureuser' // also named in cloud-init.yml
var sqlAdminUser = 'helpdeskadmin'

resource firewall 'Microsoft.Network/networkSecurityGroups@2024-05-01' = {
  name: 'helpdesk-nsg'
  location: location
  properties: {
    securityRules: [
      {
        name: 'web'
        properties: {
          priority: 100
          direction: 'Inbound'
          access: 'Allow'
          protocol: '*'
          sourceAddressPrefix: 'Internet'
          sourcePortRange: '*'
          destinationAddressPrefix: '*'
          destinationPortRanges: ['80', '443']
        }
      }
      {
        name: 'ssh-from-admin'
        properties: {
          priority: 110
          direction: 'Inbound'
          access: 'Allow'
          protocol: 'Tcp'
          sourceAddressPrefix: adminAddress
          sourcePortRange: '*'
          destinationAddressPrefix: '*'
          destinationPortRange: '22'
        }
      }
    ]
  }
}

resource network 'Microsoft.Network/virtualNetworks@2024-05-01' = {
  name: 'helpdesk-vnet'
  location: location
  properties: {
    addressSpace: { addressPrefixes: ['10.20.0.0/24'] }
    subnets: [
      {
        name: 'server'
        properties: {
          addressPrefix: '10.20.0.0/27'
          networkSecurityGroup: { id: firewall.id }
          serviceEndpoints: [{ service: 'Microsoft.Sql' }]
        }
      }
    ]
  }
}

resource address 'Microsoft.Network/publicIPAddresses@2024-05-01' = {
  name: 'helpdesk-ip'
  location: location
  sku: { name: 'Standard' }
  properties: {
    publicIPAllocationMethod: 'Static'
    dnsSettings: { domainNameLabel: dnsLabel }
  }
}

resource card 'Microsoft.Network/networkInterfaces@2024-05-01' = {
  name: 'helpdesk-nic'
  location: location
  properties: {
    ipConfigurations: [
      {
        name: 'main'
        properties: {
          privateIPAllocationMethod: 'Dynamic'
          subnet: { id: network.properties.subnets[0].id }
          publicIPAddress: { id: address.id }
        }
      }
    ]
  }
}

resource server 'Microsoft.Compute/virtualMachines@2024-07-01' = {
  name: 'helpdesk-vm'
  location: location
  identity: { type: 'SystemAssigned' }
  properties: {
    hardwareProfile: { vmSize: vmSize }
    securityProfile: {
      securityType: 'TrustedLaunch'
      uefiSettings: { secureBootEnabled: true, vTpmEnabled: true }
    }
    storageProfile: {
      imageReference: {
        publisher: 'Canonical'
        offer: 'ubuntu-24_04-lts'
        sku: 'server'
        version: 'latest'
      }
      osDisk: {
        createOption: 'FromImage'
        diskSizeGB: 64
        managedDisk: { storageAccountType: 'Premium_LRS' }
      }
    }
    osProfile: {
      computerName: 'helpdesk'
      #disable-next-line adminusername-should-not-be-literal // it is a name, not a secret, and SSH takes no passwords
      adminUsername: adminUser
      customData: loadFileAsBase64('cloud-init.yml')
      linuxConfiguration: {
        disablePasswordAuthentication: true
        ssh: {
          publicKeys: [{ path: '/home/${adminUser}/.ssh/authorized_keys', keyData: sshPublicKey }]
        }
      }
    }
    networkProfile: { networkInterfaces: [{ id: card.id }] }
    diagnosticsProfile: { bootDiagnostics: { enabled: true } }
  }
}

resource sql 'Microsoft.Sql/servers@2023-08-01' = {
  name: 'helpdesk-${suffix}'
  location: location
  properties: {
    administratorLogin: sqlAdminUser
    administratorLoginPassword: sqlAdminPassword
    minimalTlsVersion: '1.2'
    // Needed for the rule below. Without any other rule, nothing on the internet can connect.
    publicNetworkAccess: 'Enabled'
  }

  resource onlyTheServer 'virtualNetworkRules' = {
    name: 'only-the-server'
    properties: { virtualNetworkSubnetId: network.properties.subnets[0].id }
  }

  resource database 'databases' = {
    name: 'HelpDesk'
    location: location
    sku: { name: 'Basic', tier: 'Basic' }
    properties: { requestedBackupStorageRedundancy: 'Local' }
  }
}

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: 'helpdesk${suffix}'
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    allowBlobPublicAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }

  resource blobs 'blobServices' = {
    name: 'default'
    // A deleted or overwritten backup can be brought back for two weeks.
    properties: {
      deleteRetentionPolicy: { enabled: true, days: 14 }
      containerDeleteRetentionPolicy: { enabled: true, days: 14 }
    }

    resource backups 'containers' = {
      name: 'backups'
    }
  }

  resource cleanup 'managementPolicies' = {
    name: 'default'
    dependsOn: [blobs]
    properties: {
      policy: {
        rules: [
          {
            name: 'keep-uploads-30-days'
            type: 'Lifecycle'
            definition: {
              filters: { blobTypes: ['blockBlob'], prefixMatch: ['backups/uploads-'] }
              actions: { baseBlob: { delete: { daysAfterModificationGreaterThan: 30 } } }
            }
          }
        ]
      }
    }
  }
}

// "Storage Blob Data Contributor" on the backups only, for the server itself.
resource serverMayWriteBackups 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage::blobs::backups.id, server.id, 'backup-writer')
  scope: storage::blobs::backups
  properties: {
    principalId: server.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId(
      'Microsoft.Authorization/roleDefinitions',
      'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
    )
  }
}

output serverAddress string = address.properties.ipAddress
output freeDomain string = address.properties.dnsSettings.fqdn
output sqlServer string = sql.properties.fullyQualifiedDomainName
output sqlAdminUser string = sqlAdminUser
output backupAccount string = storage.name
output signIn string = 'ssh ${adminUser}@${address.properties.ipAddress}'
