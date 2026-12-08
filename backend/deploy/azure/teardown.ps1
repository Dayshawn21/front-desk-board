# Deletes everything ./deploy/azure/deploy.ps1 created: the whole resource
# group, which holds only the web app and its free plan.
#
#   cd backend
#   ./deploy/azure/teardown.ps1

param([switch]$Yes)

. "$PSScriptRoot/common.ps1"

if ((Az group exists --name $ResourceGroup) -ne 'true') {
    Write-Host "Nothing to delete: there's no resource group $ResourceGroup."
    return
}
if (-not $Yes) {
    $answer = Read-Host "Delete the resource group $ResourceGroup (the front desk API and its plan)? Type 'delete' to go on"
    if ($answer -ne 'delete') { Write-Host 'Nothing deleted.'; return }
}

Write-Step "Deleting resource group $ResourceGroup (a minute or two)"
Az group delete --name $ResourceGroup --yes --output none
Write-Step 'Done.'
