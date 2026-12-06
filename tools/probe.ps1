# Read-only VIA probe for the H83 Pro (VID 0xFFFE, PID 0x001B).
# Sends only GET commands; never writes keymap/EEPROM.
param([string]$Out = "$PSScriptRoot\probe-result.json")
Add-Type -Path "$PSScriptRoot\ViaProbe.cs"
$kb = [ViaHid]::Open(0xFFFE, 0x001B)
function hex($b, $n = 16) { ($b[0..($n - 1)] | ForEach-Object { $_.ToString('X2') }) -join ' ' }
$r = [ordered]@{}
try {
    $p = $kb.Cmd(0x01); $r.protocol = ([int]$p[1] -shl 8) -bor $p[2]; "protocol: $($r.protocol)  raw: $(hex $p)"
    $l = $kb.Cmd(0x11); $r.layers = $l[1]; "layers: $($r.layers)  raw: $(hex $l)"
    foreach ($id in 1..4) { $v = $kb.Cmd(0x02, $id); "kbvalue $id raw: $(hex $v 8)"; $r["kbvalue$id"] = hex $v 8 }
    $m = $kb.Cmd(0x0C); $r.macroCount = $m[1]; $s = $kb.Cmd(0x0D); $r.macroBuf = ([int]$s[1] -shl 8) -bor $s[2]
    "macros: $($r.macroCount) buffer: $($r.macroBuf)"

    # keycode grid via GET_KEYCODE (layer 0); out-of-range returns 0
    $grid = @()
    foreach ($row in 0..11) {
        $line = @()
        foreach ($col in 0..23) { $k = $kb.Cmd(0x04, 0, $row, $col); $line += (([int]$k[4] -shl 8) -bor $k[5]) }
        $grid += , $line
    }
    $r.grid0 = $grid
    "grid layer0 (row: keycodes hex):"
    for ($i = 0; $i -lt $grid.Count; $i++) { "{0,2}: {1}" -f $i, (($grid[$i] | ForEach-Object { $_.ToString('X4') }) -join ' ') }

    # raw buffer, first 2 layers worth assuming up to 12x24
    $buf = New-Object System.Collections.Generic.List[int]
    for ($off = 0; $off -lt 1200; $off += 28) {
        $b = $kb.Cmd(0x12, ($off -shr 8), ($off -band 0xFF), 28)
        for ($j = 0; $j -lt 28; $j += 2) { $buf.Add((([int]$b[4 + $j] -shl 8) -bor $b[5 + $j])) }
    }
    $r.buffer = $buf

    # custom menu / lighting channels probe: channel 1..5, value ids 1..4
    $light = [ordered]@{}
    foreach ($ch in 1..5) { foreach ($vid in 1..5) { $c = $kb.Cmd(0x08, $ch, $vid); $light["ch$ch-v$vid"] = hex $c 6 } }
    $r.custom = $light
    "custom get (cmd ch val d0 d1 d2):"; $light.GetEnumerator() | ForEach-Object { "  $($_.Key): $($_.Value)" }

    # encoders (layer0, idx 0..1, cw/ccw)
    $enc = @(); foreach ($e in 0..1) { foreach ($d in 0..1) { $x = $kb.Cmd(0x14, 0, $e, $d); $enc += hex $x 6 } }
    $r.encoders = $enc; "encoders: $($enc -join ' | ')"
}
finally { $kb.Dispose() }
$r | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 $Out
"saved $Out"
