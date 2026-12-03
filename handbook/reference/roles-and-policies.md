---
title: Roles and policies
kind: reference
policy: read
topics: [roles, access]
also: [permission, access rights, roll, roller, behörighet, behörigheter, vem får, plattformsadministratör, förvaltningsadministratör, granskare, redaktör, läsbehörighet]
since: 0.13.0
generated: true
sources: [contracts/admin/v1/permissions.json, src/admin-ui/src/utils/labels.ts, src/Kalla.Domain/Admin/PermissionMatrix.cs]
---

# Roles and policies

Which role holds which policy, the policies the admin API checks on every call.

## Which role holds which policy?

A role is given at sign-in, and each role holds a set of policies; the admin API checks a policy on every call. Roles add up: a person with two roles holds the policies of both. Each row of the table is one policy and says yes for every role that holds it.

| Policy | Platform administrator | Department administrator | Processing editor | Reviewer | Skill editor | Editor | Read access |
|---|---|---|---|---|---|---|---|
| `admin` | yes | no | no | no | no | no | no |
| `edit` | yes | yes | no | no | no | yes | no |
| `edit-or-edit-pipelines` | yes | yes | yes | no | no | yes | no |
| `edit-or-edit-skills` | yes | yes | no | no | yes | yes | no |
| `edit-pipelines` | yes | yes | yes | no | no | no | no |
| `edit-skills` | yes | yes | no | no | yes | no | no |
| `feedback` | yes | yes | no | yes | no | no | yes |
| `feedback-comments` | no | yes | no | yes | no | no | no |
| `manage` | yes | yes | no | no | no | no | no |
| `read` | yes | yes | yes | yes | yes | yes | yes |
| `read-skills` | yes | yes | no | yes | yes | yes | yes |
| `review` | no | no | no | yes | no | no | no |

## Policy admin

The policy `admin` is held by: *Platform administrator*. It covers: platform objects and every department.

## Policy edit

The policy `edit` is held by: *Platform administrator*, *Department administrator*, *Editor*.

## Policy edit-or-edit-pipelines

The policy `edit-or-edit-pipelines` is held by: *Platform administrator*, *Department administrator*, *Processing editor*, *Editor*.

## Policy edit-or-edit-skills

The policy `edit-or-edit-skills` is held by: *Platform administrator*, *Department administrator*, *Skill editor*, *Editor*.

## Policy edit-pipelines

The policy `edit-pipelines` is held by: *Platform administrator*, *Department administrator*, *Processing editor*.

## Policy edit-skills

The policy `edit-skills` is held by: *Platform administrator*, *Department administrator*, *Skill editor*.

## Policy feedback

The policy `feedback` is held by: *Platform administrator*, *Department administrator*, *Reviewer*, *Read access*. It covers: the Feedback page's list and totals: not the editor roles.

## Policy feedback-comments

The policy `feedback-comments` is held by: *Department administrator*, *Reviewer*. It covers: reveal one feedback comment.

## Policy manage

The policy `manage` is held by: *Platform administrator*, *Department administrator*. It covers: platform and department admins (department admins within their departments).

## Policy read

The policy `read` is held by: *Platform administrator*, *Department administrator*, *Processing editor*, *Reviewer*, *Skill editor*, *Editor*, *Read access*. It covers: every rag-* role. A user without one gets 403 on every `/api` call.

## Policy read-skills

The policy `read-skills` is held by: *Platform administrator*, *Department administrator*, *Reviewer*, *Skill editor*, *Editor*, *Read access*. It covers: the Skills pages: every role but the pipeline editor. Combined from the policies those roles hold, so no role's own policies change.

## Policy review

The policy `review` is held by: *Reviewer*. It covers: open a conversation for review. No administrative role grants conversation content.

## Platform administrator

The role *Platform administrator* (`rag-platform-admin`) holds the policies `admin`, `edit`, `edit-or-edit-pipelines`, `edit-or-edit-skills`, `edit-pipelines`, `edit-skills`, `feedback`, `manage`, `read`, `read-skills`.

## Department administrator

The role *Department administrator* (`rag-department-admin`) holds the policies `edit`, `edit-or-edit-pipelines`, `edit-or-edit-skills`, `edit-pipelines`, `edit-skills`, `feedback`, `feedback-comments`, `manage`, `read`, `read-skills`.

## Processing editor

The role *Processing editor* (`rag-pipeline-editor`) holds the policies `edit-or-edit-pipelines`, `edit-pipelines`, `read`.

## Reviewer

The role *Reviewer* (`rag-reviewer`) holds the policies `feedback`, `feedback-comments`, `read`, `read-skills`, `review`.

## Skill editor

The role *Skill editor* (`rag-skill-editor`) holds the policies `edit-or-edit-skills`, `edit-skills`, `read`, `read-skills`.

## Editor

The role *Editor* (`rag-editor`) holds the policies `edit`, `edit-or-edit-pipelines`, `edit-or-edit-skills`, `read`, `read-skills`.

## Read access

The role *Read access* (`rag-viewer`) holds the policies `feedback`, `read`, `read-skills`.
