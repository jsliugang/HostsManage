param(
    [Parameter(Position = 0)][string]$Action,
    [Parameter(Position = 1)][string]$Identifier,
    [Parameter(Position = 2)][string]$RecordName,
    [Parameter(Position = 3)][string]$Token,
    [Parameter(Position = 4)][string]$ZoneName
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$ak = $env:HOSTSMANAGE_HUAWEI_AK
$sk = $env:HOSTSMANAGE_HUAWEI_SK
$region = if ($env:HOSTSMANAGE_HUAWEI_REGION) { $env:HOSTSMANAGE_HUAWEI_REGION.Trim() } else { 'cn-north-4' }
$projectId = $env:HOSTSMANAGE_HUAWEI_PROJECT_ID
$endpoint = if ($env:HOSTSMANAGE_HUAWEI_ENDPOINT) { $env:HOSTSMANAGE_HUAWEI_ENDPOINT.Trim().TrimEnd('/') } else { "https://dns.$region.myhuaweicloud.com" }

function Fail([string]$Message) {
    Write-Error "Huawei DNS: $Message"
    exit 1
}

if (-not $Action -or -not $RecordName) {
    Fail 'missing arguments. Expected: create/delete {Identifier} {RecordName} {Token} {ZoneName}'
}
if (-not $ak -or -not $sk) {
    Fail 'missing HOSTSMANAGE_HUAWEI_AK / SK environment variables'
}
if (-not $ZoneName) {
    # Fallback: strip the _acme-challenge prefix and try the last two labels.
    $ZoneName = ($RecordName -replace '^_acme-challenge\.', '').TrimEnd('.')
}

function Get-HexHash([byte[]]$Bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return (($sha.ComputeHash($Bytes) | ForEach-Object { $_.ToString('x2') }) -join '') }
    finally { $sha.Dispose() }
}

function Get-HmacHex([string]$Key, [string]$Text) {
    $hmac = [Security.Cryptography.HMACSHA256]::new([Text.Encoding]::UTF8.GetBytes($Key))
    try { return (($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text)) | ForEach-Object { $_.ToString('x2') }) -join '') }
    finally { $hmac.Dispose() }
}

function Invoke-HuaweiApi {
    param(
        [Parameter(Mandatory = $true)][string]$Method,
        [Parameter(Mandatory = $true)][string]$PathAndQuery,
        [string]$Body = ''
    )

    $uri = [Uri]($endpoint + $PathAndQuery)
    $path = $uri.AbsolutePath
    $query = $uri.Query.TrimStart('?')
    $queryParts = @()
    if ($query) {
        foreach ($part in $query.Split('&')) {
            if (-not $part) { continue }
            $kv = $part.Split('=', 2)
            $key = [Uri]::UnescapeDataString($kv[0])
            $value = if ($kv.Length -gt 1) { [Uri]::UnescapeDataString($kv[1]) } else { '' }
            $queryParts += [pscustomobject]@{ Key = $key; Value = $value }
        }
    }
    $canonicalQuery = ($queryParts | Sort-Object Key, Value | ForEach-Object {
            ([Uri]::EscapeDataString($_.Key)) + '=' + ([Uri]::EscapeDataString($_.Value))
        }) -join '&'

    $timestamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ')
    $contentType = if ($Body) { 'application/json' } else { '' }
    $headers = @{
        'X-Sdk-Date' = $timestamp
    }
    if ($contentType) { $headers['Content-Type'] = $contentType }
    $signedHeaderNames = if ($contentType) { 'content-type;host;x-sdk-date' } else { 'host;x-sdk-date' }
    $canonicalHeaders = if ($contentType) {
        "content-type:$contentType`nhost:$($uri.Host)`nx-sdk-date:$timestamp`n"
    } else {
        "host:$($uri.Host)`nx-sdk-date:$timestamp`n"
    }

    $bodyBytes = [Text.Encoding]::UTF8.GetBytes($Body)
    $bodyHash = Get-HexHash $bodyBytes
    $canonicalRequest = "$Method`n$path`n$canonicalQuery`n$canonicalHeaders`n$signedHeaderNames`n$bodyHash"
    $stringToSign = "SDK-HMAC-SHA256`n$timestamp`n$(Get-HexHash ([Text.Encoding]::UTF8.GetBytes($canonicalRequest)))"
    $signature = Get-HmacHex $sk $stringToSign
    $headers['Authorization'] = "SDK-HMAC-SHA256 Access=$ak, SignedHeaders=$signedHeaderNames, Signature=$signature"

    $request = @{
        Uri         = $uri
        Method      = $Method
        Headers     = $headers
        ErrorAction = 'Stop'
    }
    if ($Body) {
        $request['ContentType'] = 'application/json'
        $request['Body'] = $bodyBytes
    }

    return Invoke-RestMethod @request
}

function Find-Zone {
    $name = $ZoneName.TrimEnd('.')
    $response = Invoke-HuaweiApi -Method 'GET' -PathAndQuery "/v2/zones?name=$([Uri]::EscapeDataString($name)).&type=public"
    $zone = @($response.zones) | Select-Object -First 1
    if (-not $zone) {
        # Some Huawei accounts return the public zone without type=public.
        $response = Invoke-HuaweiApi -Method 'GET' -PathAndQuery "/v2/zones?name=$([Uri]::EscapeDataString($name))."
        $zone = @($response.zones) | Select-Object -First 1
    }
    if (-not $zone) { Fail "zone not found: $name" }
    return $zone
}

function Find-RecordSet([string]$zoneId) {
    $query = "/v2/zones/$zoneId/recordsets?" +
             "name=$([Uri]::EscapeDataString($RecordName.TrimEnd('.'))).&type=TXT"
    $response = Invoke-HuaweiApi -Method 'GET' -PathAndQuery $query
    return @($response.recordsets) | Select-Object -First 1
}

$zone = Find-Zone
$existing = Find-RecordSet $zone.id
$quotedToken = '"' + $Token + '"'

if ($Action -eq 'create') {
    if ($existing) {
        $records = @($existing.records) + $quotedToken | Select-Object -Unique
        $body = @{
            name    = $RecordName.TrimEnd('.') + '.'
            type    = 'TXT'
            ttl     = if ($existing.ttl) { [int]$existing.ttl } else { 60 }
            records = $records
        } | ConvertTo-Json -Depth 5 -Compress
        Invoke-HuaweiApi -Method 'PUT' -PathAndQuery "/v2/zones/$($zone.id)/recordsets/$($existing.id)" -Body $body | Out-Null
    }
    else {
        $body = @{
            name    = $RecordName.TrimEnd('.') + '.'
            type    = 'TXT'
            ttl     = 60
            records = @($quotedToken)
        } | ConvertTo-Json -Depth 5 -Compress
        Invoke-HuaweiApi -Method 'POST' -PathAndQuery "/v2/zones/$($zone.id)/recordsets" -Body $body | Out-Null
    }
    Write-Output "created $RecordName"
    exit 0
}

if ($Action -eq 'delete') {
    if (-not $existing) {
        Write-Output "record already absent: $RecordName"
        exit 0
    }

    $remaining = @($existing.records | Where-Object { $_ -ne $quotedToken -and $_ -ne $Token })
    if ($remaining.Count -gt 0) {
        $body = @{
            name    = $existing.name
            type    = 'TXT'
            ttl     = if ($existing.ttl) { [int]$existing.ttl } else { 60 }
            records = $remaining
        } | ConvertTo-Json -Depth 5 -Compress
        Invoke-HuaweiApi -Method 'PUT' -PathAndQuery "/v2/zones/$($zone.id)/recordsets/$($existing.id)" -Body $body | Out-Null
    }
    else {
        Invoke-HuaweiApi -Method 'DELETE' -PathAndQuery "/v2/zones/$($zone.id)/recordsets/$($existing.id)" | Out-Null
    }
    Write-Output "deleted $RecordName"
    exit 0
}

Fail "unknown action: $Action"

