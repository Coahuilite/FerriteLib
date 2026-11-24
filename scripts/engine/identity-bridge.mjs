import fs from 'node:fs';
import path from 'node:path';
import { findPwsh7, runSync } from './runtime.mjs';

const FILE_IDENTITY_PS = `
$ErrorActionPreference = 'Stop'
$cfg = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('__PAYLOAD_B64__')) | ConvertFrom-Json
$p = [string]$cfg.p
$typeReq = [string]$cfg.t
$fv = [Diagnostics.FileVersionInfo]::GetVersionInfo($p).ProductVersion
$an = [Reflection.AssemblyName]::GetAssemblyName($p)
$stream = [IO.File]::OpenRead($p)
try {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $asm = $reader.GetAssemblyDefinition()
        $mvid = $reader.GetGuid($reader.GetModuleDefinition().Mvid).ToString()
        $attrs = @{}
        $metaRows = [Collections.Generic.List[object]]::new()
        foreach ($h in $asm.GetCustomAttributes()) {
            $ca = $reader.GetCustomAttribute($h)
            if ($ca.Constructor.Kind -ne 'MemberReference') { continue }
            $mr = $reader.GetMemberReference([System.Reflection.Metadata.Ecma335.MetadataTokens]::MemberReferenceHandle(
                [System.Reflection.Metadata.Ecma335.MetadataTokens]::GetRowNumber($ca.Constructor)))
            if ($mr.Parent.Kind -ne 'TypeReference') { continue }
            $tr = $reader.GetTypeReference([System.Reflection.Metadata.Ecma335.MetadataTokens]::TypeReferenceHandle(
                [System.Reflection.Metadata.Ecma335.MetadataTokens]::GetRowNumber($mr.Parent)))
            $full = $reader.GetString($tr.Namespace) + '.' + $reader.GetString($tr.Name)
            if ($full -eq 'System.Reflection.AssemblyMetadataAttribute') {
                $blob = $reader.GetBlobReader($ca.Value)
                if ($blob.ReadUInt16() -ne 1) { throw 'Invalid AssemblyMetadataAttribute blob.' }
                $k = $blob.ReadSerializedString()
                $v = $blob.ReadSerializedString()
                $metaRows.Add([ordered]@{ key = $k; value = $v })
                continue
            }
            if ($full -in @('System.Reflection.AssemblyConfigurationAttribute','System.Reflection.AssemblyInformationalVersionAttribute','System.Runtime.Versioning.TargetFrameworkAttribute')) {
                $blob = $reader.GetBlobReader($ca.Value)
                if ($blob.ReadUInt16() -ne 1) { throw "Invalid attribute blob for $full." }
                $attrs[$full] = $blob.ReadSerializedString()
            }
        }
        $refs = @(foreach ($rh in $reader.AssemblyReferences) {
            $r = $reader.GetAssemblyReference($rh)
            $reader.GetString($r.Name)
        })
        $result = [ordered]@{
            productVersion = $fv
            assemblyVersion = $asm.Version.ToString()
            assemblyNameVersion = $an.Version.ToString()
            simpleName = $reader.GetString($asm.Name)
            fullName = $an.FullName
            mvid = $mvid
            configuration = $attrs['System.Reflection.AssemblyConfigurationAttribute']
            informationalVersion = $attrs['System.Reflection.AssemblyInformationalVersionAttribute']
            framework = $attrs['System.Runtime.Versioning.TargetFrameworkAttribute']
            assemblyMetadata = @($metaRows.ToArray())
            references = $refs
        }
    } finally { $pe.Dispose() }
} finally { $stream.Dispose() }
if ($typeReq) {
    $loaded = [Reflection.Assembly]::LoadFile($p)
    $t = $loaded.GetType($typeReq)
    if ($null -eq $t) {
        $result.typeConstants = [ordered]@{ typeName = $typeReq; typePresent = $false; fields = [ordered]@{} }
    } else {
        $fields = [ordered]@{}
        foreach ($f in $t.GetFields([Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::Static -bor [Reflection.BindingFlags]::FlattenHierarchy)) {
            if ($f.IsLiteral -and -not $f.IsInitOnly) {
                $fields[$f.Name] = $f.GetRawConstantValue()
            }
        }
        $result.typeConstants = [ordered]@{ typeName = $typeReq; typePresent = $true; fields = $fields }
    }
}
$result | ConvertTo-Json -Depth 8 -Compress
`;

function toHostPath(p) {
  const abs = path.resolve(p);
  if (process.platform !== 'win32' && abs.startsWith('/mnt/') && abs.length > 6 && abs[6] === '/') {
    const drive = abs[5].toUpperCase();
    return `${drive}:${abs.slice(6).replace(/\//g, '\\')}`;
  }
  return abs;
}

export function readFileIdentity(dllPath, options = {}) {
  const abs = path.resolve(dllPath);
  if (!fs.existsSync(abs) || !fs.statSync(abs).isFile()) {
    throw new Error(`Assembly file missing: ${abs}`);
  }
  const pwsh = findPwsh7();
  const payloadB64 = Buffer.from(JSON.stringify({ p: toHostPath(abs), t: options.constantsType || '' }), 'utf8').toString('base64');
  const script = FILE_IDENTITY_PS.replace('__PAYLOAD_B64__', payloadB64);
  const res = runSync(pwsh, ['-NoProfile', '-NonInteractive', '-Command', script], {
    timeoutMs: 30000,
  });
  if (res.exitCode !== 0) {
    throw new Error(`File identity probe failed (exit ${res.exitCode}) for ${abs}: ${String(res.stderr).trim()}`);
  }
  const parsed = JSON.parse(String(res.stdout).trim());
  if (!Array.isArray(parsed.assemblyMetadata)) {
    parsed.assemblyMetadata = parsed.assemblyMetadata ? [parsed.assemblyMetadata] : [];
  }
  if (!Array.isArray(parsed.references)) {
    parsed.references = parsed.references ? [parsed.references] : [];
  }
  return parsed;
}

export function extractUniqueMetadataValue(metadataRows, key, { required = false } = {}) {
  const matches = metadataRows.filter((row) => row && row.key === key);
  if (matches.length === 0) {
    if (required) throw new Error(`Missing required AssemblyMetadata key '${key}'.`);
    return null;
  }
  if (matches.length > 1) {
    throw new Error(`Duplicate AssemblyMetadata key '${key}' (${matches.length} rows).`);
  }
  return matches[0].value ?? null;
}

export function extractMetadataPair(metadataRows, firstKey, secondKey) {
  const first = metadataRows.filter((row) => row && row.key === firstKey);
  const second = metadataRows.filter((row) => row && row.key === secondKey);
  if (first.length === 0 && second.length === 0) return null;
  if (first.length !== 1 || second.length !== 1) {
    throw new Error(`Payload must contain exactly one '${firstKey}' and one '${secondKey}' stamp when either is present.`);
  }
  return { first: first[0].value, second: second[0].value };
}

export function evaluateMsBuildProperties(projectFile, propertyNames, extraMsBuildProps = {}) {
  const absProj = path.resolve(projectFile);
  if (!fs.existsSync(absProj)) {
    throw new Error(`MSBuild project file missing: ${absProj}`);
  }
  const dotnet = process.env.SCRIPT_ENGINE_DOTNET_EXE || (process.platform === 'win32' ? 'dotnet.exe' : 'dotnet');
  const args = ['msbuild', toHostPath(absProj), '-nologo', '-v:q', `-getProperty:${propertyNames.join(',')}`];
  for (const [k, v] of Object.entries(extraMsBuildProps)) {
    args.push(`-p:${k}=${v}`);
  }
  const env = { ...process.env, DOTNET_NOLOGO: '1' };
  const res = runSync(dotnet, args, { env, timeoutMs: 60000 });
  if (res.exitCode !== 0) {
    throw new Error(`dotnet msbuild identity evaluation failed (exit ${res.exitCode}): ${String(res.stderr || res.stdout).trim()}`);
  }
  const parsed = JSON.parse(String(res.stdout).trim());
  return parsed.Properties || {};
}
