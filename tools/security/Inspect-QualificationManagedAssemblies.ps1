# Read-only managed PE observations. Never loads or executes an application DLL.
# Scope: hashes raw method bodies, CLR metadata with ONLY the module MVID
# bytes normalized, managed resources, and the pre-metadata .text bytes.
# This is narrower than full PE equivalence and cannot authorize execution.
param([Parameter(Mandatory=$true)][string]$PayloadRoot)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.Reflection.Metadata
function HashBytes([byte[]]$bytes) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
}
function Read-U16([byte[]]$b,[int]$p) {
    if($p -lt 0 -or $p+2 -gt $b.Length){throw 'Truncated metadata'}
    [BitConverter]::ToUInt16($b,$p)
}
function Read-U32([byte[]]$b,[int]$p) {
    if($p -lt 0 -or $p+4 -gt $b.Length){throw 'Truncated metadata'}
    [BitConverter]::ToUInt32($b,$p)
}
function Observe-Assembly([string]$name) {
    $path=Join-Path $PayloadRoot $name
    $stream=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try {
        $pe=[System.Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            if(-not $pe.HasMetadata -or $null -eq $pe.PEHeaders.CorHeader){throw 'Managed assembly required'}
            $reader=[System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            $module=$reader.GetModuleDefinition()
            $mvid=$reader.GetGuid($module.Mvid)
            $metadata=[byte[]]$pe.GetMetadata().GetContent()
            # Locate the actual GUID heap, not a global search/replace in code.
            if((Read-U32 $metadata 0) -ne 0x424A5342){throw 'Bad CLR metadata signature'}
            $pos=16+[int](Read-U32 $metadata 12)
            $streamCount=Read-U16 $metadata ($pos+2)
            $pos+=4
            $heapOffset=-1;$heapSize=0
            for($i=0;$i -lt $streamCount;$i++){
                $offset=[int](Read-U32 $metadata $pos)
                $size=[int](Read-U32 $metadata ($pos+4))
                $n=$pos+8;$end=$n
                while($end -lt $metadata.Length -and $metadata[$end] -ne 0){$end++}
                if($end -ge $metadata.Length){throw 'Invalid metadata stream name'}
                $label=[Text.Encoding]::ASCII.GetString($metadata,$n,$end-$n)
                if($label -ceq '#GUID'){$heapOffset=$offset;$heapSize=$size}
                $pos=$n+4*[int][Math]::Ceiling(($end-$n+1)/4.0)
            }
            $guidIndex=[System.Reflection.Metadata.Ecma335.MetadataTokens]::GetHeapOffset($module.Mvid)
            $mvidOffset=$heapOffset+16*($guidIndex-1)
            if($heapOffset -lt 0 -or $guidIndex -lt 1 -or $mvidOffset+16 -gt $heapOffset+$heapSize -or $mvidOffset+16 -gt $metadata.Length){throw 'Invalid module MVID offset'}
            if([guid]::new([byte[]]$metadata[$mvidOffset..($mvidOffset+15)]) -ne $mvid){throw 'MVID offset verification failed'}
            [Array]::Clear($metadata,$mvidOffset,16)
            $methodRows=[Collections.Generic.List[string]]::new()
            $methodIndex=0
            foreach($h in $reader.MethodDefinitions){
                $methodIndex++
                $method=$reader.GetMethodDefinition($h)
                if($method.RelativeVirtualAddress -eq 0){continue}
                $body=[System.Reflection.Metadata.PEReaderExtensions]::GetMethodBody($pe,$method.RelativeVirtualAddress)
                $raw=[byte[]]$pe.GetSectionData($method.RelativeVirtualAddress).GetContent(0,$body.Size)
                $methodRows.Add(('{0:x8}|{1}|{2}' -f (0x06000000+$methodIndex),$body.Size,(HashBytes $raw)))
            }
            $cor=$pe.PEHeaders.CorHeader
            $res=$cor.ResourcesDirectory
            $resourceHash=if($res.Size -gt 0){HashBytes ([byte[]]$pe.GetSectionData($res.RelativeVirtualAddress).GetContent(0,$res.Size))}else{HashBytes ([byte[]]@())}
            $section=@($pe.PEHeaders.SectionHeaders | Where-Object {$_.Name -ceq '.text'})
            if($section.Count -ne 1){throw 'Expected one .text section'}
            $prefixLength=$cor.MetadataDirectory.RelativeVirtualAddress-$section[0].VirtualAddress
            if($prefixLength -lt 0 -or $prefixLength -gt $section[0].SizeOfRawData){throw 'Unexpected managed metadata layout'}
            $prefix=[byte[]]$pe.GetSectionData($section[0].VirtualAddress).GetContent(0,$prefixLength)
            [ordered]@{
                file=$name
                sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
                normalizedMetadataSha256=HashBytes $metadata
                rawMethodBodiesSha256=HashBytes ([Text.Encoding]::UTF8.GetBytes(($methodRows -join "`n")))
                methodBodyCount=$methodRows.Count
                managedResourcesSha256=$resourceHash
                preMetadataTextSha256=HashBytes $prefix
                preMetadataTextBytes=$prefixLength
                moduleMvid=$mvid.ToString('D')
                hasStrongName=($cor.StrongNameSignatureDirectory.Size -ne 0)
            }
        } finally {$pe.Dispose()}
    } finally {$stream.Dispose()}
}
$results=@(foreach($name in @('CRC.PracticeManager.dll','PracticeManager.Core.dll','PracticeManager.Persistence.Sqlite.dll')){Observe-Assembly $name})
Write-Host 'BEGIN CRC STATIC MANAGED COMPARISON'
Write-Host (ConvertTo-Json -InputObject $results -Depth 4 -Compress)
Write-Host 'END CRC STATIC MANAGED COMPARISON'
