// Minimal Azure infrastructure for the baseline SupportDesk deployment:
// one Ubuntu VM running the Docker Compose stack (see deploy/azure/README.md).
// Usage:
//   az deployment group create -g <resource-group> -f main.bicep \
//     -p adminPublicKey="$(cat ~/.ssh/id_ed25519.pub)"

@description('Region for all resources.')
param location string = resourceGroup().location

@description('VM name prefix.')
param namePrefix string = 'supportdesk'

@description('VM size.')
param vmSize string = 'Standard_B2s'

@description('Admin username for SSH.')
param adminUsername string = 'supportdesk'

@description('SSH public key for the admin user.')
param adminPublicKey string

resource nsg 'Microsoft.Network/networkSecurityGroups@2023-11-01' = {
  name: '${namePrefix}-nsg'
  location: location
  properties: {
    securityRules: [
      { name: 'ssh',   properties: { priority: 1000, direction: 'Inbound', access: 'Allow', protocol: 'Tcp', sourceAddressPrefix: '*', sourcePortRange: '*', destinationAddressPrefix: '*', destinationPortRange: '22' } }
      { name: 'http',  properties: { priority: 1010, direction: 'Inbound', access: 'Allow', protocol: 'Tcp', sourceAddressPrefix: '*', sourcePortRange: '*', destinationAddressPrefix: '*', destinationPortRange: '80' } }
      { name: 'https', properties: { priority: 1020, direction: 'Inbound', access: 'Allow', protocol: 'Tcp', sourceAddressPrefix: '*', sourcePortRange: '*', destinationAddressPrefix: '*', destinationPortRange: '443' } }
    ]
  }
}

resource vnet 'Microsoft.Network/virtualNetworks@2023-11-01' = {
  name: '${namePrefix}-vnet'
  location: location
  properties: {
    addressSpace: { addressPrefixes: ['10.20.0.0/24'] }
    subnets: [
      { name: 'default', properties: { addressPrefix: '10.20.0.0/24', networkSecurityGroup: { id: nsg.id } } }
    ]
  }
}

resource publicIp 'Microsoft.Network/publicIPAddresses@2023-11-01' = {
  name: '${namePrefix}-pip'
  location: location
  sku: { name: 'Standard' }
  properties: { publicIPAllocationMethod: 'Static' }
}

resource nic 'Microsoft.Network/networkInterfaces@2023-11-01' = {
  name: '${namePrefix}-nic'
  location: location
  properties: {
    ipConfigurations: [
      {
        name: 'ipconfig1'
        properties: {
          subnet: { id: vnet.properties.subnets[0].id }
          publicIPAddress: { id: publicIp.id }
          privateIPAllocationMethod: 'Dynamic'
        }
      }
    ]
  }
}

resource vm 'Microsoft.Compute/virtualMachines@2024-03-01' = {
  name: '${namePrefix}-vm'
  location: location
  properties: {
    hardwareProfile: { vmSize: vmSize }
    osProfile: {
      computerName: namePrefix
      adminUsername: adminUsername
      linuxConfiguration: {
        disablePasswordAuthentication: true
        ssh: { publicKeys: [ { path: '/home/${adminUsername}/.ssh/authorized_keys', keyData: adminPublicKey } ] }
      }
      // Installs Docker on first boot; deploy the compose stack afterwards per the runbook.
      customData: base64('#cloud-config\npackages: [ca-certificates, curl]\nruncmd:\n  - curl -fsSL https://get.docker.com | sh\n')
    }
    storageProfile: {
      imageReference: { publisher: 'Canonical', offer: 'ubuntu-24_04-lts', sku: 'server', version: 'latest' }
      osDisk: { createOption: 'FromImage', diskSizeGB: 64, managedDisk: { storageAccountType: 'StandardSSD_LRS' } }
    }
    networkProfile: { networkInterfaces: [ { id: nic.id } ] }
  }
}

output publicIpAddress string = publicIp.properties.ipAddress
