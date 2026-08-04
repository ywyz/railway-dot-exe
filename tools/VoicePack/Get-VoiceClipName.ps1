[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, ValueFromPipeline = $true)]
    [AllowEmptyString()]
    [string] $Text
)

process {
    # Keep byte-for-byte compatibility with VoiceService.cpp: FNV-1a over
    # UTF-16 code units, low byte first. PowerShell [char] is UTF-16.
    [Numerics.BigInteger] $hash = 14695981039346656037
    [Numerics.BigInteger] $prime = 1099511628211
    [Numerics.BigInteger] $mask = [Numerics.BigInteger]::Parse('18446744073709551615')
    foreach ($character in $Text.ToCharArray()) {
        [UInt32] $value = [UInt32][char]$character
        $hash = (($hash -bxor ($value -band 0xff)) * $prime) -band $mask
        $hash = (($hash -bxor (($value -shr 8) -band 0xff)) * $prime) -band $mask
    }
    'utterance-{0:x16}.wav' -f $hash
}
