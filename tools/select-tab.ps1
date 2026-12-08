# Selects a TabItem by name in H83 Studio via UI Automation, then captures the window.
param([Parameter(Mandatory)][string]$Tab, [string]$Out = "$PSScriptRoot\window.png")
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$p = Get-Process KBStudio | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$cond = New-Object System.Windows.Automation.AndCondition(
    (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::TabItem)),
    (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Tab)))
$item = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
if (-not $item) { throw "Tab '$Tab' not found" }
$item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
Start-Sleep -Milliseconds 600
& "$PSScriptRoot\capture-window.ps1" -Out $Out
