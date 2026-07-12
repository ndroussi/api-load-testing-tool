#!/usr/bin/env node
'use strict';

const { spawn, spawnSync } = require('child_process');
const path = require('path');
const fs = require('fs');

// Colors for terminal formatting
const colors = {
  reset: '\x1b[0m',
  red: '\x1b[31m',
  yellow: '\x1b[33m',
  cyan: '\x1b[36m',
  bold: '\x1b[1m'
};

function checkDotNetRuntime() {
  // Check if dotnet binary is accessible
  const check = spawnSync('dotnet', ['--list-runtimes'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
  
  if (check.error && check.error.code === 'ENOENT') {
    return { available: false, reason: 'dotnet executable not found in PATH' };
  }

  const output = (check.stdout || '') + (check.stderr || '');
  
  // If dotnet works, check if .NET 8 (or higher) runtime is installed or if --version works
  const hasNet8OrHigherRuntime = /Microsoft\.NETCore\.App\s+([8-9]|\d{2,})\./.test(output);
  
  if (hasNet8OrHigherRuntime) {
    return { available: true };
  }

  // Fallback: check dotnet --version in case only SDK or newer runtime is installed
  const versionCheck = spawnSync('dotnet', ['--version'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
  if (versionCheck.status === 0 && /^([8-9]|\d{2,})\./.test((versionCheck.stdout || '').trim())) {
    return { available: true };
  }

  return { available: false, reason: '.NET 8.0 or compatible runtime not detected' };
}

function printMissingDotNetError(reason) {
  console.error('\n' + colors.red + colors.bold + '❌ @accellware/api-load-test execution error' + colors.reset);
  console.error(colors.yellow + `Reason: ${reason}` + colors.reset);
  console.error('\nThis CLI application requires the ' + colors.bold + '.NET 8 Runtime' + colors.reset + ' (or newer) to be installed and available in your PATH.');
  console.error('\n👉 ' + colors.cyan + 'Download and install .NET 8 from: https://dotnet.microsoft.com/download/dotnet/8.0' + colors.reset + '\n');
}

const runtimeCheck = checkDotNetRuntime();
if (!runtimeCheck.available) {
  printMissingDotNetError(runtimeCheck.reason);
  process.exit(1);
}

const dllPath = path.join(__dirname, '../dist/Accellware.ApiLoadTest.dll');
if (!fs.existsSync(dllPath)) {
  console.error('\n' + colors.red + colors.bold + '❌ Compiled binary not found at: ' + dllPath + colors.reset);
  console.error(colors.yellow + 'If you are installing or building from source, please run `npm run build` (`dotnet publish -c Release -o ./dist`) inside the `npm/` directory before invoking the CLI.' + colors.reset + '\n');
  process.exit(1);
}

// Spawn the .NET application
const child = spawn('dotnet', [dllPath, ...process.argv.slice(2)], {
  stdio: 'inherit',
  windowsHide: false
});

// Forward termination signals to the child process
const forwardSignal = (signal) => {
  if (child.pid) {
    child.kill(signal);
  }
};

process.on('SIGINT', () => forwardSignal('SIGINT'));
process.on('SIGTERM', () => forwardSignal('SIGTERM'));

child.on('error', (err) => {
  console.error(colors.red + `❌ Failed to start child process: ${err.message}` + colors.reset);
  process.exit(1);
});

child.on('close', (code, signal) => {
  if (signal === 'SIGINT') {
    process.exit(130);
  } else if (signal === 'SIGTERM') {
    process.exit(143);
  } else {
    process.exit(code !== null ? code : 0);
  }
});
