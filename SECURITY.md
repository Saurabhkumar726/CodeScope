# Security Policy

## Core Security Guarantee
CodeScope is **static-analysis only**. Uploaded DLLs, EXEs, scripts, build targets, and project code are never executed. Binary metadata reading (`PEReader` / `MetadataReader`) is treated as untrusted-input parsing and should run inside the isolated `CodeScope.Worker` container with restricted permissions in production.

## Supported Versions
| Version | Supported |
| ------- | --------- |
| 0.1.x   | Yes       |

## Reporting a Vulnerability
Please do **not** open a public GitHub issue for security vulnerabilities.
Report suspected vulnerabilities privately through GitHub Security Advisories or directly to the repository maintainer with reproduction steps and affected version.
