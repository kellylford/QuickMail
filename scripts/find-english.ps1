<#
.SYNOPSIS
  Lists the text in QuickMail's open windows that is still hard-coded English (#1313).

.DESCRIPTION
  Start QuickMail with --pseudoLocale (and a test --profileDir). Every string that comes from
  Resources/Strings.resx then reads inside white square brackets (U+27E6 and U+27E7). This
  script walks the UI Automation tree of every QuickMail window and reports each element whose
  Name, HelpText or ItemStatus has text but no opening bracket: that text never went through
  Strings. (This file is kept ASCII so Windows PowerShell 5.1 reads it correctly.)

  Rows inside lists, trees, grids and documents are marked IsData. They are mostly the user's
  own mail, folders and contacts, which are never translated, but their column text and status
  can still be English from the code, so they're listed rather than dropped.

  Speech is covered separately: in a pseudo-language run, every announcement with words outside
  the brackets is written to l10n-english.log in the profile folder. Text written straight into
  a reading pane's live region doesn't go through announcements and isn't logged.

  Opens no windows itself, but needs QuickMail running, so run it in the vmtest VM.

.PARAMETER OutFile
  CSV to write. Defaults to find-english.csv in the current folder.

.PARAMETER MaxNodes
  Stop after this many elements per window, in case a list is very long.

.EXAMPLE
  .\scripts\find-english.ps1 -OutFile C:\temp\english-main-window.csv
#>
[CmdletBinding()]
param(
    [string]$OutFile = (Join-Path (Get-Location) 'find-english.csv'),
    [int]$MaxNodes = 20000
)

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$open = [char]0x27E6
$dataTypes = @('ListItem', 'TreeItem', 'DataItem', 'Document', 'Table', 'DataGrid')

$procs = Get-Process -Name QuickMail -ErrorAction SilentlyContinue
if (-not $procs) { throw 'QuickMail is not running. Start it with --pseudoLocale first.' }

$root = [System.Windows.Automation.AutomationElement]::RootElement
$walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
$rows = [System.Collections.Generic.List[object]]::new()

function Test-Text([string]$text) {
    # Text worth reporting: has a letter, and none of it came through Strings.
    -not [string]::IsNullOrWhiteSpace($text) -and $text -match '\p{L}' -and -not $text.Contains($open)
}

foreach ($proc in $procs) {
    $cond = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)

    foreach ($window in $windows) {
        try { $title = $window.Current.Name }
        catch [System.Windows.Automation.ElementNotAvailableException] { continue }   # closed meanwhile
        $count = 0
        # Depth-first, carrying whether an ancestor is a data container and which window the
        # element is in. An owned dialog sits in the tree as a child Window of its owner, so its
        # controls are reported under the dialog's own title, not the owner's.
        $stack = [System.Collections.Generic.Stack[object]]::new()
        $stack.Push(@($window, $false, $title))
        while ($stack.Count -gt 0 -and $count -lt $MaxNodes) {
            $item, $inData, $inWindow = $stack.Pop()
            $count++
            try {
                $info = $item.Current
                $type = $info.ControlType.ProgrammaticName -replace '^ControlType\.', ''
                if ($type -eq 'Window') {
                    $inWindow = if ([string]::IsNullOrWhiteSpace($info.Name)) { "$inWindow > (untitled window)" } else { $info.Name }
                }
                $isData = $inData -or ($dataTypes -contains $type)
                foreach ($prop in @(
                        @{ Name = 'Name'; Text = $info.Name },
                        @{ Name = 'HelpText'; Text = $info.HelpText },
                        @{ Name = 'ItemStatus'; Text = $info.ItemStatus })) {
                    if (Test-Text $prop.Text) {
                        $rows.Add([pscustomobject]@{
                                Window       = $inWindow
                                ControlType  = $type
                                AutomationId = $info.AutomationId
                                Property     = $prop.Name
                                IsData       = $isData
                                Text         = $prop.Text
                            })
                    }
                }
                $child = $walker.GetFirstChild($item)
                # Collect at most what MaxNodes still allows, so a huge list can't run away.
                $room = $MaxNodes - $count - $stack.Count
                $children = [System.Collections.Generic.List[object]]::new()
                while ($child -and $children.Count -lt $room) { $children.Add($child); $child = $walker.GetNextSibling($child) }
                # Owned dialogs go on the stack last so they are walked first: a big message list
                # in the owner must not use up MaxNodes before the dialog is reached.
                $windows = [System.Collections.Generic.List[object]]::new()
                for ($i = $children.Count - 1; $i -ge 0; $i--) {
                    $isWindow = $false
                    try { $isWindow = $children[$i].Current.ControlType -eq [System.Windows.Automation.ControlType]::Window }
                    catch [System.Windows.Automation.ElementNotAvailableException] { }
                    if ($isWindow) { $windows.Add($children[$i]) } else { $stack.Push(@($children[$i], $isData, $inWindow)) }
                }
                foreach ($w in $windows) { $stack.Push(@($w, $isData, $inWindow)) }
            }
            catch [System.Windows.Automation.ElementNotAvailableException] {
                # The element went away while we walked; nothing to report.
            }
        }
        if ($count -ge $MaxNodes) { Write-Warning "Stopped after $MaxNodes elements in '$title' (last in '$inWindow')." }
    }
}

$rows | Export-Csv -Path $OutFile -NoTypeInformation -Encoding utf8
$ui = @($rows | Where-Object { -not $_.IsData })
Write-Host "English outside data rows: $($ui.Count). In data rows: $($rows.Count - $ui.Count). Written to $OutFile"
$ui | Group-Object Window | Sort-Object Count -Descending |
    ForEach-Object { Write-Host ("  {0,5}  {1}" -f $_.Count, $_.Name) }
