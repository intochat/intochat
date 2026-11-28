param(
    [Parameter(Mandatory = $false)]
    [object]$WebhookData
)

$ErrorActionPreference = 'Stop'

$SubscriptionId = '{{subscriptionId}}'
$TargetResourceGroup = '{{targetResourceGroup}}'
$ExcludedResourceGroups = @('LeedGenerator', 'leedgenerator', 'sv', 'NetworkWatcherRG')

function Test-IsExcludedResourceGroup {
    param([string]$Name)
    foreach ($excludedName in $ExcludedResourceGroups) {
        if ([string]::Equals($Name, $excludedName, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }
    return $false
}

if ([string]::IsNullOrWhiteSpace($env:IDENTITY_ENDPOINT) -or [string]::IsNullOrWhiteSpace($env:IDENTITY_HEADER)) {
    throw 'System-Assigned Managed Identity environment variables (IDENTITY_ENDPOINT / IDENTITY_HEADER) are not available.'
}

$tokenUri = $env:IDENTITY_ENDPOINT + '?resource=https://management.azure.com/&api-version=2019-08-01'
$tokenResponse = Invoke-RestMethod -Method GET -Uri $tokenUri -Headers @{ 'X-IDENTITY-HEADER' = $env:IDENTITY_HEADER }
$accessToken = $tokenResponse.access_token
if ([string]::IsNullOrWhiteSpace($accessToken)) {
    throw 'Failed to acquire ARM access token from Automation Account System-Assigned Managed Identity.'
}

$headers = @{
    'Authorization' = 'Bearer ' + $accessToken
    'Content-Type'  = 'application/json'
}

$rgUri = 'https://management.azure.com/subscriptions/' + $SubscriptionId + '/resourceGroups/' + $TargetResourceGroup + '?api-version=2024-03-01'
$rg = Invoke-RestMethod -Method GET -Uri $rgUri -Headers $headers
$rgName = [string]$rg.name

if (Test-IsExcludedResourceGroup -Name $rgName) {
    Write-Output ('SKIP protected resource group: ' + $rgName)
    return
}

if ($rgName -notmatch '^intochat-') {
    Write-Output ('SKIP non-intochat resource group (prefix allowlist): ' + $rgName)
    return
}

$rgManagedBy = ''
if ($null -ne $rg.tags -and $null -ne $rg.tags.'managed-by') {
    $rgManagedBy = [string]$rg.tags.'managed-by'
}
$rgHasManagedByTag = [string]::Equals($rgManagedBy, 'intochat', [System.StringComparison]::OrdinalIgnoreCase)

$stoppedResources = New-Object System.Collections.Generic.List[string]

# 1. Stop all Microsoft.App/containerApps in the matching intochat-* RG.
$appsUri = 'https://management.azure.com/subscriptions/' + $SubscriptionId + '/resourceGroups/' + $rgName + '/providers/Microsoft.App/containerApps?api-version=2025-01-01'
$appsResponse = Invoke-RestMethod -Method GET -Uri $appsUri -Headers $headers
foreach ($app in $appsResponse.value) {
    $appManagedBy = ''
    if ($null -ne $app.tags -and $null -ne $app.tags.'managed-by') {
        $appManagedBy = [string]$app.tags.'managed-by'
    }
    $isManaged = $rgHasManagedByTag -or [string]::Equals($appManagedBy, 'intochat', [System.StringComparison]::OrdinalIgnoreCase)
    if (-not $isManaged) {
        Write-Output ('SKIP untagged ContainerApp (missing managed-by=intochat): ' + $app.id)
        continue
    }
    $stopAppUri = 'https://management.azure.com' + $app.id + '/stop?api-version=2025-01-01'
    Write-Output ('STOPPING ContainerApp: ' + $app.id)
    Invoke-RestMethod -Method POST -Uri $stopAppUri -Headers $headers | Out-Null
    $stoppedResources.Add([string]$app.id)
}

# 2. Stop all active Microsoft.App/jobs executions and prevent non-Manual triggers in the matching intochat-* RG.
$jobsUri = 'https://management.azure.com/subscriptions/' + $SubscriptionId + '/resourceGroups/' + $rgName + '/providers/Microsoft.App/jobs?api-version=2025-01-01'
$jobsResponse = Invoke-RestMethod -Method GET -Uri $jobsUri -Headers $headers
foreach ($job in $jobsResponse.value) {
    $jobManagedBy = ''
    if ($null -ne $job.tags -and $null -ne $job.tags.'managed-by') {
        $jobManagedBy = [string]$job.tags.'managed-by'
    }
    $isManaged = $rgHasManagedByTag -or [string]::Equals($jobManagedBy, 'intochat', [System.StringComparison]::OrdinalIgnoreCase)
    if (-not $isManaged) {
        Write-Output ('SKIP untagged ContainerApps Job (missing managed-by=intochat): ' + $job.id)
        continue
    }
    $execsUri = 'https://management.azure.com' + $job.id + '/executions?api-version=2025-01-01'
    $execsResponse = Invoke-RestMethod -Method GET -Uri $execsUri -Headers $headers
    foreach ($exec in $execsResponse.value) {
        $execStatus = [string]$exec.properties.status
        if ([string]::Equals($execStatus, 'Running', [System.StringComparison]::OrdinalIgnoreCase) -or [string]::Equals($execStatus, 'Processing', [System.StringComparison]::OrdinalIgnoreCase)) {
            $stopExecUri = 'https://management.azure.com' + $job.id + '/executions/' + $exec.name + '/stop?api-version=2025-01-01'
            Write-Output ('STOPPING ContainerApps Job execution: ' + $job.id + '/executions/' + $exec.name)
            Invoke-RestMethod -Method POST -Uri $stopExecUri -Headers $headers | Out-Null
            $stoppedResources.Add([string]$job.id + '/executions/' + [string]$exec.name)
        }
    }
    $triggerType = ''
    if ($null -ne $job.properties -and $null -ne $job.properties.configuration -and $null -ne $job.properties.configuration.triggerType) {
        $triggerType = [string]$job.properties.configuration.triggerType
    }
    if (-not [string]::Equals($triggerType, 'Manual', [System.StringComparison]::OrdinalIgnoreCase)) {
        $disableTriggerBody = @{ properties = @{ configuration = @{ triggerType = 'Manual'; replicaRetryLimit = 0; manualTriggerConfig = @{ parallelism = 1; replicaCompletionCount = 1 } } } } | ConvertTo-Json -Depth 5 -Compress
        $patchJobUri = 'https://management.azure.com' + $job.id + '?api-version=2025-01-01'
        Write-Output ('DISABLING non-Manual trigger on ContainerApps Job: ' + $job.id)
        try {
            Invoke-RestMethod -Method PATCH -Uri $patchJobUri -Headers $headers -Body $disableTriggerBody | Out-Null
            $stoppedResources.Add([string]$job.id + '#trigger-disabled')
        } catch {
            Write-Warning ('FAILED to disable non-Manual trigger on ContainerApps Job ' + $job.id + ': ' + $_.Exception.Message)
        }
    }
}

# 3. Stop all running Microsoft.DBforPostgreSQL/flexibleServers in the matching intochat-* RG.
$pgUri = 'https://management.azure.com/subscriptions/' + $SubscriptionId + '/resourceGroups/' + $rgName + '/providers/Microsoft.DBforPostgreSQL/flexibleServers?api-version=2024-08-01'
$pgResponse = Invoke-RestMethod -Method GET -Uri $pgUri -Headers $headers
foreach ($server in $pgResponse.value) {
    $pgManagedBy = ''
    if ($null -ne $server.tags -and $null -ne $server.tags.'managed-by') {
        $pgManagedBy = [string]$server.tags.'managed-by'
    }
    $isManaged = $rgHasManagedByTag -or [string]::Equals($pgManagedBy, 'intochat', [System.StringComparison]::OrdinalIgnoreCase)
    if (-not $isManaged) {
        Write-Output ('SKIP untagged PostgreSQL server (missing managed-by=intochat): ' + $server.id)
        continue
    }
    $state = [string]$server.properties.state
    if ([string]::Equals($state, 'Stopped', [System.StringComparison]::OrdinalIgnoreCase)) {
        Write-Output ('ALREADY STOPPED PostgreSQL server: ' + $server.id)
        continue
    }
    $stopPgUri = 'https://management.azure.com' + $server.id + '/stop?api-version=2024-08-01'
    Write-Output ('STOPPING PostgreSQL server: ' + $server.id)
    Invoke-RestMethod -Method POST -Uri $stopPgUri -Headers $headers | Out-Null
    $stoppedResources.Add([string]$server.id)
}

Write-Output ('IntoChat Cost Breaker complete. Stopped ' + $stoppedResources.Count + ' resource(s):')
foreach ($rid in $stoppedResources) {
    Write-Output ('  STOPPED: ' + $rid)
}
