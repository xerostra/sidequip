#!/bin/sh
# Runs on a Mac with the .NET 10 SDK. Asks the system everything the chat needs, changes nothing and shows nothing.
cd "$(dirname "$0")" || exit 1; export DOTNET_CLI_TELEMETRY_OPTOUT=1 AVALONIA_TELEMETRY_OPTOUT=1
dotnet run --project tests/GameChat.Core.Tests | grep -v '^PASS\|^server'; dotnet run --project tests/GameChat.App.Tests -- mac
