# Signing Windows installers

The [source release](releases.md) is separate. The Code and Local Agent signing workflows
are manual. Their artifacts expire after seven days. This repository is public,
so treat Actions artifacts as downloadable by signed-in GitHub users. Keep
credentials and private information out of the build output. Publishing a
verified Code installer requires a separate approval and an existing release.
Local Agent installers never go through this publication step.

## Before the first release

The build and signing workflows and [their scripts](../eng/Signing) must be on the default
`develop` branch. Use a reviewed revision. Keep that revision unchanged from
the first build through the final signature. If the branch advances, restart
from the build. The WinUI source comes from the exact dispatch commit. The public SDK, Framework inputs and external actions are pinned to commits. Review those pins with every release.

1. Confirm that `windows-signing` allows only the `develop` branch, requires a
   human reviewer and disallows administrator bypass. The configured reviewer
   can approve their own dispatch. A second reviewer is required to enforce
   separation of duties in a single-maintainer organization.
2. Confirm that the managed identity has only the Certificate Profile Signer
   role on the intended Public Trust profile. Pin the regional endpoint and
   publisher during provisioning. There are no signing passwords, service
   principal secrets or certificate private keys in GitHub.
3. Keep these environment variables in GitHub. Use `AZURE_CLIENT_ID`,
   `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_SIGNING_RESOURCE_GROUP`,
   `AZURE_SIGNING_ACCOUNT`, `AZURE_SIGNING_PROFILE`, `AZURE_SIGNING_ENDPOINT`
   and `AZURE_SIGNING_PUBLISHER`. The enterprise repository's OIDC template
   includes `repo`, `context`, `workflow_ref` and `event_name`, in that order.
   This affects any future OIDC integration in this repository.
4. Select **Windows signing → Run workflow → Preflight** on `develop`.
   Approve only the expected run. Check that Azure login, the identity,
   signing permission and certificate privacy checks pass. This requests
   no signatures. If login fails, compare the issuer, audience and exact
   subject including immutable IDs against the Azure federated credential.
   Never log a token or broaden the subject to troubleshoot.

## Build and sign

1. Run **Windows release build** on `develop`. Choose **Code** or **Agent**,
   **Payload**, and the intended three-part Windows version. Record its run ID.
   This job has no Azure login or OIDC permission. It produces the full layout
   and a separate archive of unsigned first-party files.
2. Review the build commit, tests and files. Obtain the artifact ID and digest
   of **unsigned-Code-Payload** or **unsigned-Agent-Payload**. Do not select the
   layout. Verify the SHA-256 against the ZIP bytes downloaded from GitHub.
   The API digest starts with `sha256:`. Enter only the 64 hexadecimal digits.

   ```powershell
   gh api "repos/gaia-framework/gaia-code-windows/actions/runs/$runId/artifacts" --jq '.artifacts[] | {name,id,digest,expired}'
   ```

3. Run **Windows signing** with the matching product, stage, artifact ID and
   approved hash. Choose **Validate** to exercise the download, extraction,
   tool and Azure checks without signing. Choose **Sign** in a separate
   dispatch to request billable signatures. Before approval, check the
   workflow revision and inputs. Record the successful signing run ID.
4. Run **Windows release build** again for **Installer** with the same
   product and version. Supply both prior run IDs. The packaging job checks
   the workflow origins, revision, archive digest, publisher, timestamps,
   original and replacement hashes, and application version. It substitutes
   only the verified first-party files. It then builds and tests the MSI.
5. Review the resulting **unsigned-Code-Installer** or
   **unsigned-Agent-Installer** archive. Repeat step 3 for **Installer** with
   the new artifact ID and hash. Check the final `verification.json`, including
   the hashes of the signed files inside the MSI, against the payload receipt.
   Retain both receipts. Exercise the signed MSI in an isolated Windows
   environment before distributing it. Update manifest signing is separate.

Use fresh dispatches if a run fails. Do not approve a partial or ambiguous
retry. If trust must be suspended, remove the signing identity's federated
credential before deleting or renaming the GitHub environment.

## Attach the installer to a GitHub release

Use [Publish signed Windows installer](../.github/workflows/windows-publish.yml)
only for GAIA Code. The [source release](releases.md#cut-a-release) must
already exist and accept asset uploads. The tag must point directly to the
reviewed merge commit on `main`. Leave immutable releases unchanged. Compare its tree with the exact `develop` commit used
for both build and signing. The Git commits can differ after a merge, but
their complete source trees must be identical. Plan this step before starting
new work on `develop`. A hotfix on `main` needs to be synchronized first.

1. In a full checkout, fetch the release tag and compare the revisions.

   ```powershell
   git fetch origin develop main --tags
   git rev-parse 'v1.2.3^{commit}'
   git rev-parse 'v1.2.3^{tree}' 'origin/develop^{tree}'
   ```

2. For tag `v1.2.3`, use `1.2.3` for both builds. Follow the build and sign
   steps above and test the signed installer. Choose the final
   `signed-Code-Installer-<run>-1` artifact. Review its ZIP digest and
   verification receipt. Use fresh dispatches for retries.
3. Dispatch **Publish signed Windows installer** on the same `develop`
   revision. Enter the tag, full tagged commit SHA, signed artifact ID and
   lowercase ZIP SHA-256. The review job verifies the source, signing run,
   timestamped signatures, publisher, four first-party file hashes, MSI
   product identity and exact version. The summary records the reviewed
   MSI digest. No additional public Actions artifact is created.
4. Before approving `windows-signing`, compare the release ID, source and
   signing revisions and the MSI digest in the summary against your records.
   The upload job retrieves the same archive, rechecks the source and
   both digests, and uploads `GaiaCode-v1.2.3-x64.msi` to that exact release ID.
   It has no Azure login or identity token permission. The workflow refuses
   an existing installer and never replaces an asset.
5. Check the published asset digest in GitHub. If an upload is interrupted,
   inspect the release first. An existing asset requires investigation. If
   the source trees differ, leave the release source-only and prepare a new
   matching release. Keep the existing branch and approval protections.

## Local checks

Run `pwsh -NoProfile -File eng/Signing/Test-SigningGuards.ps1` from the
repository root. It includes the release guard tests and uses synthetic
GitHub and Azure responses. Run `actionlint` on all workflows. Local checks cannot confirm hosted token
exchange, real environment approval or signing as the managed identity.

## Replacing or renaming repositories

A new private repository with the same name has a new GitHub repository ID.
The Windows release identity must not silently follow a rename. Before retiring
a repository, disable its signing workflow, drain pending runs and remove the
old Azure federation before deleting or renaming its environment. Retain
historical receipts outside short-lived Actions artifacts.

1. Recreate the protected `windows-signing` environment in the replacement
   Windows repository. Verify the human reviewer, administrator bypass policy,
   exact deployment branch and eight non-secret variables. Never copy credentials.
2. Read the new repository and owner IDs and its actual OIDC configuration.
   Set the ordered claims above, update both workflows' repository checks,
   the API paths, run checks and test fixtures in `eng/Signing`.
   Verify the reviewed WinUI commit in the new history.
3. Add a single exact federated credential to the existing managed identity.
   Match the new immutable prefix, environment, workflow path, branch and
   dispatch event. Verify the issuer and Azure token exchange audience.
   Do not reuse the old subject or trust both repositories indefinitely.
4. Run the guards, then a protected Preflight, then sign and verify a private
   QA package. Confirm the retired repository no longer has access. The Azure
   certificate profile and the manual signing grant can remain unchanged.
   Review any other product's CI pins separately when moving that repository.
