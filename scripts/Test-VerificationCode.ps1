$ErrorActionPreference = 'Stop'
# Run in a fresh pwsh process. Add-Type has no regex source generator.
$source = Get-Content -Raw "$PSScriptRoot/../src/Wino.Core.Domain/Misc/VerificationCodeExtractor.cs"
$source = [regex]::Replace($source, '(?s)\[GeneratedRegex\((.*?)\)\]\s+private static partial Regex (\w+)\(\);', 'private static readonly Regex $2Instance = new Regex($1); private static Regex $2() => $2Instance;')
Add-Type -TypeDefinition $source
function Assert-Code($body, $expected, $subject = '') {
    $actual = [Wino.Core.Domain.Misc.VerificationCodeExtractor]::FromHeader($subject, $body)
    if ($actual -cne $expected) { throw "Expected [$expected], got [$actual] for [$body]" }
}
Assert-Code 'Please use the verification code below to verify that the email address belongs to you. Verification code: 123400' '123400'
foreach ($distance in 70..79) {
    $gap = ' ' * $distance
    foreach ($token in '012340', '٨٧٦٥٤٠', '123 450', 'A2B3C0', '0 1 2 3 4 0') {
        $expected = switch ($token) {
            '٨٧٦٥٤٠' { '876540' }
            default { $token.Replace(' ', '') }
        }
        Assert-Code "code$gap$token" $expected
        Assert-Code "$token${gap}verification" $expected
        Assert-Code "$gap$token" $expected 'Verification code'
    }
    Assert-Code "code${gap}123456789" $null
    Assert-Code "123456789${gap}code" $null
}
Assert-Code ('code' + (' ' * 80) + '123456') $null
Assert-Code 'رمز التحقق ١٢٣٤٥٠' '123450'
Assert-Code 'OTP 123456 10 minutes' '123456'
Assert-Code 'Order 123456' $null
# Synthetic regressions: account recovery phrases, strong context, mixed-case codes, dates, IDs, URLs/emails and cross-header matching.
Assert-Code 'Use 123400 to get back into your account' '123400'
Assert-Code '035602' '035602' 'AdsPower Sign Up Verification Code'
Assert-Code 'استخدم ١٢٣٤٥٠ لاستعادة الحساب' '123450'
Assert-Code 'رمز استرداد الحساب: 123456' '123456'
Assert-Code 'للدخول إلى حسابك استخدم 654321' '654321'
Assert-Code 'Your sign-in code is A2b3C0' 'A2b3C0'
Assert-Code 'Reset your password with a2B3c4' 'a2B3c4'
Assert-Code 'Security code: A2b3C0' 'A2b3C0'
Assert-Code 'One-time code AbC123' 'AbC123'
Assert-Code 'Authentication code: Ab12Cd' 'Ab12Cd'
Assert-Code 'Verification code: A2b3C0dE' 'A2b3C0dE'
Assert-Code 'تأكيد الهوية: A2b3C0' 'A2b3C0'
Assert-Code 'رمز التحقق AbC123' 'AbC123'
Assert-Code 'code A2b3C0' $null
Assert-Code 'Order code A2b3C0' $null
Assert-Code 'Verification code: A2b3' $null
Assert-Code 'Verification code: A2b3C0dE1' $null
Assert-Code 'Your verification code on 2026-12-28' $null
Assert-Code 'Your verification code on 28-12-2026' $null
Assert-Code 'Your verification code on 12/28/2026' $null
Assert-Code 'Your verification code on 20261228' $null
Assert-Code 'Your verification code on 28 December 2026' $null
Assert-Code 'Your verification code on ٢٨-١٢-٢٠٢٦' $null
Assert-Code 'Verification code ٢٠٢٦١٢٢٨' $null
Assert-Code 'Verification code +1 234 567' $null
Assert-Code 'Order ID: 123456. Your verification code is 654321' '654321'
Assert-Code 'Your verification code. Order ID: 123456' $null
Assert-Code 'Verification code for order ORD-123456' $null
Assert-Code 'Verify order 123456' $null
Assert-Code 'Verification code ORD12345' $null
Assert-Code 'Verify your email at https://example.com/verify/123456' $null
Assert-Code 'Your verification code is 654321. Visit https://example.com/123456' '654321'
Assert-Code 'Verification code for 123456@example.com' $null
Assert-Code 'Verify user+123456@example.com' $null
Assert-Code 'Verification code at example.com/verify/123456' $null
Assert-Code 'Verification code at 123456.com' $null
Assert-Code 'Call 123456 to verify' $null
Assert-Code 'Verification code amount: 123456' $null
Assert-Code 'Your verification code 1234.56' $null
Assert-Code 'Verify your identity. Call +1 234 567' $null
Assert-Code 'Your verification code' '123400' 'Use 123400'
Assert-Code 'Confirm your identity to continue' 'A2b3C0' 'Use A2b3C0'
Assert-Code 'A2b3C0' 'A2b3C0' 'Sign in code'
Assert-Code 'رمز التحقق ١٢٣ ٤٥٦' '123456'
Assert-Code 'Verification code ١٢-٣٤-٥٦' '123456'
Assert-Code 'Verification code 1234 5678' '12345678'
Assert-Code 'Sign-in attempt from iPhone15' $null
Assert-Code 'Login successful for user123' $null
Assert-Code (('a' * 8192) + '1') $null
Assert-Code 'Verify your account: 1 2 3 4 5 6 7 8 9' $null
Assert-Code 'Verify your account: 1-2-3-4-5-6-7-8-9' $null
foreach ($distance in 70..79) {
    $gap = ' ' * $distance
    Assert-Code 'verification' '123400' ("Use 123400" + $gap)
}
Assert-Code 'verification' $null ("Use 123400" + (' ' * 80))
function Assert-StrongHint($subject, $preview, $expected) {
    $actual = [Wino.Core.Domain.Misc.VerificationCodeExtractor]::HasStrongHint($subject, $preview)
    if ($actual -ne $expected) { throw "Expected strong hint [$expected], got [$actual] for [$subject] / [$preview]" }
}
Assert-StrongHint '' 'Your verification code' $true
Assert-StrongHint '' 'Use 123400 to get back into your account' $true
Assert-StrongHint '' 'تأكيد الهوية' $true
Assert-StrongHint 'AdsPower Sign Up Verification Code' '' $true
Assert-StrongHint '' 'Authentication code' $true
Assert-StrongHint '' 'Reset your password' $true
Assert-StrongHint '' 'Sign-in code' $true
Assert-StrongHint '' '2FA code' $true
Assert-StrongHint '' 'MFA code' $true
Assert-StrongHint '' 'Verify your identity' $true
Assert-StrongHint '' 'Verification' $true
Assert-StrongHint '' 'Your code is ready' $false
Assert-StrongHint '' 'رمز 123456' $false
Assert-StrongHint '' 'Sign-in attempt from iPhone15' $false
Assert-StrongHint '' 'Login successful for user123' $false
Assert-StrongHint '' '2FA' $false
Assert-StrongHint '' 'MFA' $false
Assert-StrongHint '' 'Reset' $false
Assert-StrongHint '' 'Security alert' $false
Assert-StrongHint '' 'Authentication' $false
Assert-StrongHint '' 'Login' $false
Assert-StrongHint '' 'Sign in' $false
Assert-StrongHint '' 'تسجيل الدخول' $false
Assert-StrongHint '' 'المصادقة' $false
Assert-Code 'Confirmation code362985If you did not request a confirmation code' '362985'
Assert-Code 'Confirmation code 362985If you did not request a confirmation code' '362985'
Assert-Code 'Please confirm your email address. Hi Mazen,Please confirm your email for your new Meta account by entering the following confirmation code.Confirmation code362985If you did not request a confirmation code, you can disregard thi…' '362985' 'Confirm your email for your new Meta account'
Assert-Code 'Verification code: A2B3C0' 'A2B3C0'
Assert-Code 'Verification code: abc123456' '123456'
'Verification code checks passed'
