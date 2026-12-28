![Ruentis: self-hosted team and customer chat](https://raw.githubusercontent.com/Audorix/Ruentis/master/docs/assets/social-preview.png)

# Knock Twice is now Ruentis

**New installations: use [`audorix/ruentis-web`](https://hub.docker.com/r/audorix/ruentis-web).** Its page has the quick start and all links.

This is the web app image under its former name. Existing installations go on working:

- Every 2.x version is published here too. It is the same image as `audorix/ruentis-web`.
- From 3.0 on, new versions are only at `audorix/ruentis-web`. The images already here stay.

## Change to the new name

In your Compose file or `docker/.env.production`, replace `ikemyle/knocktwice-api` with `audorix/ruentis-api` and `ikemyle/knocktwice-web` with `audorix/ruentis-web`. Change nothing else, and above all keep the Compose project name and the volumes: they hold your data. Guide: [Upgrade to 2.0](https://github.com/Audorix/Ruentis/blob/master/docs/upgrade-to-2.0.md)

## Tags

- `2.0.0`: release 2.0.0, the first under the name Ruentis
- `1.2.1`: release 1.2.1 (customer support desk, Serilog logging)
- `1.2.0-rc.2`: release candidate for 1.2.0; replaced by `1.2.1`
- `1.2.0-rc.1`: first release candidate for 1.2.0; replaced by `1.2.1`
- `1.1.0`: release 1.1.0
- `latest`: the newest release

Use the same version for the API and web images.

## Links

- Source and issues: https://github.com/Audorix/Ruentis
- Changelog: https://github.com/Audorix/Ruentis/blob/master/CHANGELOG.md
