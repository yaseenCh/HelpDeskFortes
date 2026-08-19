#!/usr/bin/env bash
# Fails when likely secrets are committed. Ran locally and in CI.
set -euo pipefail
cd "$(dirname "$0")/.."

violations=0

# Real secret material patterns (not empty config placeholders).
patterns=(
  'ClientSecret"[[:space:]]*:[[:space:]]*"[A-Za-z0-9~._-]{16,}'
  'Password=[^;"{$][^;"]{7,}'
  'AKIA[0-9A-Z]{16}'
  '-----BEGIN (RSA|EC|OPENSSH|PGP) PRIVATE KEY-----'
  'xox[bpars]-[0-9A-Za-z-]{10,}'
  'github_pat_[0-9A-Za-z_]{20,}'
)

# Files that legitimately contain the words but never real secrets.
exclude=(
  ':!*.min.css' ':!*.min.js' ':!docs/**' ':!README.md' ':!scripts/check-secrets.sh'
)

for pattern in "${patterns[@]}"; do
  if git grep -nE -e "$pattern" -- . "${exclude[@]}" | grep -vE 'supportdesk-secret|change-me|Password=supportdesk|POSTGRES_PASSWORD|MINIO_ROOT_PASSWORD|Password=\$|Username=supportdesk'; then
    echo "Potential secret matching pattern: $pattern"
    violations=1
  fi
done

if [ "$violations" -ne 0 ]; then
  echo "::error::Potential secrets found in the repository."
  exit 1
fi

echo "No committed secrets detected."
