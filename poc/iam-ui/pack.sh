#!/usr/bin/env bash
# Packs the blocks and the NEvo packages they need into ./feed, as a release would publish them.
set -euo pipefail
cd "$(dirname "$0")"
version="${1:-0.0.0-poc}"
rm -rf feed .nuget/packages/nevo.*
mkdir -p feed
# One graph, so shared dependencies build once: LoginUi and the other three pull in the rest.
for project in NEvo.Iam.LoginUi NEvo.Iam.AdminUi ../../src/NEvo.Iam.Web ../../src/NEvo.Messaging.Authorization ../../src/NEvo.Messaging.EntityFramework; do
  dotnet build "$project" -c Release -v q --nologo -p:Version="$version"
done
# Nothing builds here any more, so the packages are independent of each other.
for project in NEvo.Iam.LoginUi NEvo.Iam.AdminUi ../../src/NEvo.*; do
  if [ -d "$project/bin/Release" ]; then echo "$project"; fi
done | xargs -P 4 -I{} dotnet pack {} -c Release --no-build -v q --nologo -p:Version="$version" -o feed
ls feed
