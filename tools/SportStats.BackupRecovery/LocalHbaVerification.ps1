# Pure, deliberately narrow HBA policy verifier. No file, OS, network or database IO.
# PASS certifies only this supplied text's supported seven-rule prefix, never its
# effective runtime location, loaded state, role privileges or target association.
function Test-LocalHbaPolicy {
    param([AllowNull()][AllowEmptyString()][string]$Text)
    try {
        if ($null -eq $Text -or $Text.Length -gt 262144 -or
            $Text -match '[^\x09\x0A\x0D\x20-\x7E]') { return 'UNRESOLVED' }
        $rules = New-Object 'Collections.Generic.List[string]'
        foreach ($line in ($Text -split "`n")) {
            # PostgreSQL joins physical lines even when the continuation is in a
            # comment. Reject before removing comments so a reject cannot vanish.
            if ($line -match '\\[ \t\r]*$') { return 'UNRESOLVED' }
            # No quoted/escaped syntax, continuation, includes, name lists, regex,
            # group membership, auth options or DNS-dependent address matching.
            $body = ($line -split '#',2)[0].Trim()
            if ($body.Length -eq 0) { continue }
            $parts = @($body -split '\s+')
            $kind = $parts[0]
            if ($kind -cnotin @('local','host','hostssl','hostnossl','hostgssenc','hostnogssenc')) { return 'UNRESOLVED' }
            $expectedCount = 5
            if ($kind -ceq 'local') { $expectedCount = 4 }
            if ($parts.Count -ne $expectedCount) { return 'UNRESOLVED' }
            foreach ($name in @($parts[1],$parts[2])) {
                if ($name -cnotmatch '^[A-Za-z_][A-Za-z0-9_$-]*$' -or
                    $name -cin @('sameuser','samerole','samegroup')) { return 'UNRESOLVED' }
            }
            if ($kind -cne 'local') {
                $address = $parts[3]
                if ($address -cnotmatch '^([0-9.]+|[0-9A-Fa-f:]+)/(0|[1-9][0-9]{0,2})$') { return 'UNRESOLVED' }
                $ip = $null
                if (-not [Net.IPAddress]::TryParse($Matches[1],[ref]$ip)) { return 'UNRESOLVED' }
                $prefix = [int]$Matches[2]
                $maximum = 128
                if ($ip.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork) {
                    $maximum = 32
                    if ($Matches[1] -cnotmatch '^(0|[1-9][0-9]{0,2})(\.(0|[1-9][0-9]{0,2})){3}$') { return 'UNRESOLVED' }
                }
                if ($prefix -gt $maximum) { return 'UNRESOLVED' }
            }
            if ($parts[-1] -cnotin @('reject','scram-sha-256','md5','password','trust','peer')) { return 'UNRESOLVED' }
            if ($parts[-1] -ceq 'peer' -and $kind -cne 'local') { return 'UNRESOLVED' }
            if ($rules.Count -ge 256) { return 'UNRESOLVED' }
            $rules.Add(($parts -join ' '))
        }
        $prefixRules = @(
            'host sportstats_test sportstats_backup 127.0.0.1/32 scram-sha-256',
            'host all sportstats_backup 0.0.0.0/0 reject',
            'host all sportstats_backup ::/0 reject',
            'host replication sportstats_backup 0.0.0.0/0 reject',
            'host replication sportstats_backup ::/0 reject',
            'local all sportstats_backup reject',
            'local replication sportstats_backup reject'
        )
        if ($rules.Count -ge $prefixRules.Count) {
            $matchesPrefix = $true
            for ($i = 0; $i -lt $prefixRules.Count; $i++) {
                if ($rules[$i] -cne $prefixRules[$i]) { $matchesPrefix = $false; break }
            }
            if ($matchesPrefix) { return 'PASS' }
        }
        # Only the first active rule can establish this simple counterexample
        # without a wider first-match model. Later or ambiguous rules stay unresolved.
        if ($rules.Count -gt 0) {
            $first = @($rules[0] -split ' ')
            if ($first[0] -cin @('host','local') -and
                $first[2] -cin @('all','sportstats_backup') -and $first[-1] -cne 'reject') {
                if ($first[0] -ceq 'host' -and
                    $first[3] -cnotin @('127.0.0.1/32','0.0.0.0/0','::/0','::1/128')) { return 'UNRESOLVED' }
                if ($first[1] -cin @('all','replication') -or
                    ($first[1] -ceq 'sportstats_test' -and
                        ($first[0] -ceq 'local' -or $first[3] -cne '127.0.0.1/32' -or $first[-1] -cne 'scram-sha-256'))) {
                    return 'FAIL'
                }
            }
        }
        return 'UNRESOLVED'
    } catch { return 'UNRESOLVED' }
}
