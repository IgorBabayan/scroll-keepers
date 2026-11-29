#!/usr/bin/env bash
# Signs release files so the app can verify its updates (see UpdateSignatureVerifier.cs).
#
#   update-signing.sh public-key <out.pem>   writes UPDATE_PUBLIC_KEY as a PEM file (embedded into the app)
#   update-signing.sh sign <file>...         writes <file>.sig for every file with UPDATE_SIGNING_KEY,
#                                            then checks each signature with UPDATE_PUBLIC_KEY
#
# Environment:
#   UPDATE_SIGNING_KEY  private key (repository secret): PEM, or the base64 of its PKCS#8 DER form
#   UPDATE_PUBLIC_KEY   matching public key (secret or variable): PEM, or the base64 of its DER form
#
# Create a key pair once (ECDSA P-256; RSA 2048+ works too) and store both in
# Settings -> Secrets and variables -> Actions:
#   openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out update-signing-key.pem
#   openssl pkey -in update-signing-key.pem -pubout -out update-public-key.pem
set -euo pipefail

die() { echo "::error::$*" >&2; exit 1; }

# PEM as is; bare base64 is wrapped in the given PEM label.
to_pem() { # <value> <label> <out>
  if [[ "$1" == *"-----BEGIN"* ]]; then
    printf '%s\n' "$1" > "$3"
  else
    { echo "-----BEGIN $2-----"; printf '%s' "$1" | tr -d ' \r\n\t' | fold -w 64; echo; echo "-----END $2-----"; } > "$3"
  fi
}

write_public_key() { # <out>
  [[ -n "${UPDATE_PUBLIC_KEY:-}" ]] || die "UPDATE_PUBLIC_KEY is not set."
  to_pem "$UPDATE_PUBLIC_KEY" "PUBLIC KEY" "$1"
  openssl pkey -pubin -in "$1" -noout 2>/dev/null || die "UPDATE_PUBLIC_KEY is not a valid public key."
}

fingerprint() { sha256sum | cut -d' ' -f1; }

case "${1:-}" in
  public-key)
    [[ $# -eq 2 ]] || die "usage: $0 public-key <out.pem>"
    write_public_key "$2"
    echo "Update public key: $(openssl pkey -pubin -in "$2" -outform DER | fingerprint)"
    ;;

  sign)
    shift
    [[ $# -gt 0 ]] || die "usage: $0 sign <file>..."
    [[ -n "${UPDATE_SIGNING_KEY:-}" ]] || die "UPDATE_SIGNING_KEY is not set."

    work=$(mktemp -d)
    trap 'rm -rf "$work"' EXIT
    umask 077
    key="$work/signing-key.pem"
    pub="$work/public-key.pem"

    to_pem "$UPDATE_SIGNING_KEY" "PRIVATE KEY" "$key"
    openssl pkey -in "$key" -noout 2>/dev/null || die "UPDATE_SIGNING_KEY is not a valid private key."
    write_public_key "$pub"

    # A mismatch would ship an app that rejects every future update: stop before publishing anything.
    [[ "$(openssl pkey -in "$key" -pubout -outform DER | fingerprint)" == \
       "$(openssl pkey -pubin -in "$pub" -outform DER | fingerprint)" ]] \
      || die "UPDATE_SIGNING_KEY does not match UPDATE_PUBLIC_KEY."

    for file in "$@"; do
      [[ -f "$file" ]] || die "Not a file: $file"
      openssl dgst -sha256 -sign "$key" -out "$file.sig" "$file"
      openssl dgst -sha256 -verify "$pub" -signature "$file.sig" "$file" > /dev/null \
        || die "Signature check failed: $file"
      echo "Signed $(basename "$file")"
    done
    ;;

  *)
    die "usage: $0 public-key <out.pem> | sign <file>..."
    ;;
esac
