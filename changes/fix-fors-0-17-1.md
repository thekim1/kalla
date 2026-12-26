- **On Fors 0.17.1**: the Portainer stack pins the gateway's 0.17.1 images. The gateway gets Amazon Bedrock, Google
  Vertex AI and the Gemini API as providers and can send email notifications, no longer loses a budget's warning when
  several requests run at once, and leaves out a setting that a model does not have instead of refusing the request.
  Its integration contract is unchanged.
- **The Portainer stack file says where to take it from**: a release, not the repository. Between releases the
  repository's copy can need a newer database than its images create; `kalla-migrate` then fails and Källa does not
  start until the release's file is applied.
