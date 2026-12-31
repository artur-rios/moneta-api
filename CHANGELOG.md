# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Turning manual Pix on and off (UC-11, FR-PA-14, moneta-docs#12), for a seller's Owners: an Admin or a Viewer may
  read it and is answered `403` to a change, and so is anyone while the seller is suspended. A checkout offers it
  as the next entry says (UC-24).
  - `GET /api/sellers/{sellerId}/manual-pix`, for any member, of a suspended seller too, answers `on`, `pixKey`,
    `receiverName` and `receiverCity`; a seller that never turned it on is off, with the other three `null`.
  - `PUT /api/sellers/{sellerId}/manual-pix` with `pixKey`, `receiverName` and `receiverCity` turns it on, or
    changes them while it is on, and answers the setting as kept. The key is a CPF or a CNPJ with valid check digits,
    an email of at most 77 characters, a phone with its plus sign and country (`+5511987654321`) or a random key (a
    UUID with its dashes); it is taken with or without punctuation and kept without it, an email and a random key in
    lower case. `400` names each field that is missing or invalid: the key, the name (at most 25 characters) and the
    city (at most 15), which is what a BR Code carries of them.
  - `DELETE /api/sellers/{sellerId}/manual-pix` turns it off and keeps the key, the name and the city. Off already,
    or never turned on, it answers the setting as it is and changes nothing.
  - Each change is kept in the change history as a `PaymentAccount` change of the seller, with `manualPix` before
    and after.
  - A new table, `manual_pix`, one row per seller at most (migration `AddManualPix`).
- Paying a checkout by manual Pix, and confirming or rejecting the payment by hand (UC-24, FR-CK-19, FR-CK-20,
  FR-CK-31, moneta-docs#25). No company is called: the customer pays to the seller's own Pix key, and the payment
  counts only once an Owner or Admin confirms it.
  - The checkout page (`GET /api/checkouts/{publicId}` and every answer that carries the page) has
    `manualPixOffered`: true when the seller's manual Pix is on, the currency is BRL, no active account is in the
    seller's Pix order for BRL, the seller is not suspended, the checkout can still be paid and money is due now
    (not with a trial the customer can still have, nor a total of zero). It is not one of `methods`, which stay the
    methods a payment account takes.
  - `POST /api/checkouts/{publicId}/payments` takes `method`: `Card`, which is also what leaving it out means, or
    `ManualPix`. With `ManualPix` it answers `202`, the checkout is `Processing`, and `checkout.manualPix` has
    `code`, `reference` and `amount`: the code is the BR Code, to show as a QR code and as text to copy, with the
    seller's key, the amount and a reference of 10 letters and digits the API generates. The receiver's name and
    city are written in it without accents, as the standard's character set asks. `409` when `manualPixOffered`
    is false, and for `Pix`, `PixAutomatico` and `PayPal`, which no release takes yet; `403` when the seller is
    suspended; the email code of FR-CK-37 is asked first, as for a card.
  - `GET /api/sellers/{sellerId}/manual-pix-payments`, for any member, of a suspended seller too, lists the
    `Pending` manual Pix payments, the one waiting longest first (at most 200, with `more`): `id`, `amount`,
    `currency`, `reference`, the customer, the product, and `checkoutState` with `checkoutExpiresAt`. A payment
    started before manual Pix was turned off is still listed, and still confirmed or rejected.
  - `POST /api/sellers/{sellerId}/manual-pix-payments/{id}/confirm` and `.../reject`, for the Owners and Admins of
    an active seller. Confirmed, the payment is `Succeeded` and the checkout `Paid`, with the subscription (which
    has no default payment method) or the paid bill, and the events of any paid checkout. Rejected, the payment
    is `Failed` and the checkout `Failed` with the failure code `manual_pix_rejected`, the app is sent
    `checkout.failed`, and the customer may pay again until the checkout expires. `403` for a Viewer or a suspended
    seller, `404` when the seller has no manual Pix payment with that identifier, `409` when it was already
    confirmed or rejected, or changed while this was answered: of two answers at once one is kept. Nothing changes
    on a `403`, `404` or `409`.
  - A checkout that expires or is canceled while it waits leaves the payment `Pending`. Confirmed then, the payment
    is `Succeeded` and recorded as owed back, the answer has `payment.returnOutsideMoneta` true and the message
    says the money must be returned to the customer outside Moneta; the checkout stays as it ended, nothing is
    created and no event is sent. Moneta never refunds a manual Pix payment itself. Recording that the money was
    returned (FR-RF-07) is not built yet.
  - Each confirmation and rejection is kept in the change history as a `ManualPixPayment` change, with the member,
    the payment's state before and after, its amount and its reference.
  - The `payment` table gains two check constraints (a manual Pix payment has no payment account, and leaves
    `Pending` only with the member who answered it) and an index of the manual Pix payments still `Pending`
    (migration `AddManualPixPayments`).

### Fixed

- A refund the company did not act on is dropped, and nothing is refunded (UC-34 AF-03): the refund was never
  deleted, so the seller's refund (`POST /api/sellers/{sellerId}/payments/{id}/refunds`) and the customer's
  (`POST /api/customer-area/payments/{id}/refund`) answered `500` instead of `503`, trying again answered `409`
  while it stayed `Pending`, and the `settle-refunds` job went on asking the company for it, every 5 minutes for 23
  hours, as for a refund whose answer was lost. The job's own run ended on the first late payment whose company
  could not be reached (FR-CK-30), leaving the others to a later pass.

## [0.3.0] - 2026-12-23

### Security

- A payment no longer joins an existing customer through an email nobody proved (BR-58). Before, on a checkout an
  app opened without a customer, the payer could type any customer's email: the payment joined that customer, and
  the app, given that customer's id, opened their customer area for the payer. Now:
  - A checkout an app opens with a customer or an email keeps that email (the customer's own, for a customer); the
    page shows it with `emailFixed` and a different one answers `400` (FR-CK-36).
  - On a checkout opened with neither, an email that is already a customer's is emailed a six-digit code, valid for
    15 minutes and 5 tries; the page shows `emailCodeSent` and `emailCodeTriesLeft`, sends the code to
    `POST /api/checkouts/{publicId}/email-code`, and loading the card fields or paying answers `409` until then.
    Giving the details again sends a new code; too many codes to one email answer `429` with `Retry-After`
    (FR-CK-37).

### Changed

- `ArturRios.Billing.Stripe.Gateway` 0.4.0: Moneta talks to Stripe at API version `2026-12-16.endive` (was
  `2026-11-18.endive`). Endive versions after the first only add, and nothing Moneta uses changed. Stripe's webhook
  events from an endpoint still registered at `2026-11-18.endive` keep being read; move the endpoints in the Stripe
  Dashboard to `2026-12-16.endive` to match.

## [0.2.3] - 2026-12-17

### Fixed

- Apps can read a checkout (`GET /api/v1/checkouts/{id}`, FR-CK-21), as the App API specifies: the route was
  missing, so every read answered `404`, and `ArturRios.Billing.Moneta` could neither read a checkout's state nor
  cancel one, since it reads the checkout before canceling it. An Open or Failed checkout past its expiry reads as
  `Expired`; another seller's checkout answers `404`.

## [0.2.2] - 2026-12-17

### Fixed

- Setting a new password from a reset link (`POST /api/auth/password-reset`, FR-AU-16) works: the new password was
  relayed to Heimdall under the wrong field name, so every reset answered `400` "Password is required." and
  "Password must be at least 8 characters.", whatever the password.

## [0.2.1] - 2026-12-17

### Fixed

- Messages no longer name Heimdall, which a person using Moneta never sees: account creation's `503` is "Account
  creation is unavailable right now. Try again later."; accepting an invitation while sign-in is down answers "Sign-in
  is unavailable right now. Try again later."; a restricted account's `403` is "Your account's data processing is
  restricted, so Moneta cannot be used."; and a sign-in Heimdall could not read is "The sign-in could not be read.".
- A Heimdall that answers a requested registration code as sent but without the code (one older than caller delivery)
  is now logged as a warning, so the operator learns why every account creation answers `503`.

## [0.2.0] - 2026-12-17

### Added

- Creating an account from an invitation (FR-AU-14, moneta-docs#96): `POST /api/invitations/{token}/account` with
  `name` and `password`, anonymous and limited per address. For the invitation's address it asks Heimdall for a
  registration code delivered to Moneta, registers the address in Moneta's scope with it at once, and signs the
  person in, answering as `POST /api/auth/sign-in` does. `409` "This address already has an account. Sign in
  instead." or "This invitation can no longer create an account. Ask for a new one."; `400` with Heimdall's own
  messages for a name or password it refuses; `503` when Heimdall cannot register anyone. The code and the password
  are kept nowhere. The invitation stays open, to be accepted next.
- Password recovery (FR-AU-15, FR-AU-16, UC-45): `POST /api/auth/password-recovery` (`202` with the same message
  for every address) and `POST /api/auth/password-reset` (`400` with Heimdall's message for a bad token or
  password, `429` when Heimdall limits the caller), both anonymous and limited per address.

### Changed

- Inviting a seller or a member no longer asks Heimdall anything (FR-PL-02 withdrawn): the invitee gets one email,
  Moneta's, whose one link opens the invitation's page, where they create their account or sign in. New invitations
  record `heimdallResult` `NotAsked`; a Heimdall refusal or outage no longer stops an invitation.

### Fixed

- Creating an account from an invitation (`POST /api/invitations/{token}/account`) now has a budget per invitation
  (IR-10, the same as the customer area's per-email budget): past it, `429` "Too many attempts with this invitation.
  Try again later." with `Retry-After`, before Heimdall is asked for a code. Every attempt spends a code from Moneta's
  one application budget in Heimdall, so one link's holder could otherwise make account creation unavailable for
  every invitee.
- A registration Heimdall refuses for a reason other than the form (`400`) or an existing account (`409`), such as a
  scope out of plan, is now logged as a warning with its HTTP status, instead of only answering `503`.

### Upgrading

- Needs heimdall-api 8.5.0 (caller delivery, a scope's sender) and Hermes 1.2.0 for account creation. In each
  environment a Heimdall System Admin sets Moneta's scope sender (`Moneta`, at the address listed for Heimdall's
  client in Hermes' `SENDERS`) and its password-reset link `https://<moneta-ui host>/reset-password`, and clears its
  registration-invitation link (README, Heimdall's Moneta scope). Deploy with the moneta-ui release that has the
  account form and the password pages.

## [0.1.0] - 2026-12-16

### Added

- The API's foundation (moneta-docs#1): the solution, its configuration with `--validate-configuration`,
  `--migrate` and `--rotate-secrets`, and PostgreSQL through EF Core.
- Stored secrets encrypted with AES-GCM under a versioned key, re-encrypted by `--rotate-secrets`.
- Authentication per surface: API keys on the App API (`/api/v1/`), Heimdall's and customer sessions' tokens on
  the UI API (`/api/`); the webhooks (`/webhooks/`) anonymous.
- Clients for Heimdall and Hermes, and the payment companies' gateways (Stripe).
- Rate limits for the anonymous endpoints, per address and per target.
- A scheduler running the scheduled work every interval.
- `GET /healthcheck`, `GET /api/about`, and `/metrics` and `/internal/health` on the private metrics port; the
  detailed report also lists its checks as `services`, the form yggdrasil's status API reads.
- Structured JSON logs that keep tokens, links and secrets out.
- The OpenAPI document, committed as `docs/openapi/moneta.json` and served by Swagger in Local and Development.
- The Docker image, and the `test`, `docker` and `check` CI checks.
- The OpenAPI document copied into moneta-docs' API reference on every push to `main`.
- Inviting a seller (UC-01, moneta-docs#2): `GET`, `POST /api/platform/seller-invitations` and
  `DELETE /api/platform/seller-invitations/{id}`, for the platform admin alone. Heimdall sends each address a
  registration invitation to Moneta's scope, with Moneta's application token; Moneta emails the invitation's link,
  valid for 7 days, in Portuguese and English. One open invitation per address.
- The sign-in relay: `POST /api/auth/sign-in`, `/api/auth/two-factor/verify`, `/api/auth/two-factor/resend` and
  `/api/auth/google`, one form for members and the platform admin. Heimdall's tokens last an hour and have no
  refresh: the UI signs in again.
- Queued emails: an email Hermes cannot take is kept, encrypted, and tried again by the scheduler for up to 7 days.
- Heimdall's calls carry `MONETA_HEIMDALL_CALLER_KEY` and the user's address when the key is set, so Heimdall
  rate-limits sign-in per user rather than per Moneta.
- Accepting a seller invitation (UC-02, moneta-docs#3): `GET /api/invitations/{token}` reads what a link invites to,
  without signing in, and `POST /api/invitations/{token}/accept` creates the seller, active and with nothing of its
  own, with the signed-in person as its first Owner. The person's Heimdall email must be the invitation's; Heimdall's
  record is read with their own token. One seller however often the form is sent.
- `GET /api/me/sellers`: the sellers the signed-in person is a member of, with their role.
- Members' names and emails follow Heimdall's, copied at each sign-in.
- Suspending and reactivating sellers (UC-03, moneta-docs#4): `GET /api/platform/sellers` lists the sellers by
  name with their state, creation date and number of members, and nothing inside them;
  `POST /api/platform/sellers/{id}/suspend` and `/reactivate`, for the platform admin alone, change the state and
  record it in the seller's change history.
- A seller's members (UC-04, moneta-docs#5): `GET /api/sellers/{sellerId}/members` lists them, by name, with the
  open member invitations, to any member; `POST /api/sellers/{sellerId}/member-invitations` and
  `DELETE /api/sellers/{sellerId}/member-invitations/{id}` let its Owners invite an address as an Owner, Admin or
  Viewer (Heimdall's registration invitation, then Moneta's bilingual email) and revoke open invitations.
- Every seller-area request is checked the same way: the caller must be a member of the seller, which is otherwise
  answered as if it did not exist; their role must allow the operation; and a suspended seller is read-only.
- A member invitation's link (UC-05, moneta-docs#6): `GET /api/invitations/{token}` answers it with `kind` `Member`, the
  seller's name and the role offered; `POST /api/invitations/{token}/accept` makes the signed-in person, at the
  invitation's address, a member of the seller in that role, once, even while the seller is suspended. A person
  already a member of the seller is refused with `409`.
- Changing a seller's team (UC-06, moneta-docs#7): `PUT /api/sellers/{sellerId}/members/{id}/role` and
  `DELETE /api/sellers/{sellerId}/members/{id}` let its Owners change a member's role or remove them, and
  `POST /api/sellers/{sellerId}/leave` lets any member leave, even a suspended seller. A seller always keeps an Owner:
  a change that would leave none is refused with `409`, also when two Owners demote or remove each other at once.
  Each change enters the seller's change history.
- A person removed from a seller, or who left it, is answered `403` "You are no longer a member of this seller." on
  every request to it, instead of `404`.
- A seller's settings (UC-07, moneta-docs#8): `GET /api/sellers/{sellerId}/settings` to any member, and
  `PUT /api/sellers/{sellerId}/settings` to its Owners and Admins while it is active: name, country, tax number (a
  valid CNPJ, numeric or alphanumeric, or CPF for a Brazilian seller, stored without punctuation), suspension period
  (1 to 90 days), retention period (5 to 100 years) and whether customers may type coupon codes. Each invalid field is
  named in a `400`; clearing the tax number while invoices are on is a `409`. Each change enters the change history.
- Connecting a payment account (UC-08, moneta-docs#9): `POST /api/sellers/{sellerId}/payment-accounts` for a seller's
  Owners while it is active, and `GET /api/sellers/{sellerId}/payment-accounts` for any member. The company is asked
  to accept the credentials before anything is saved (`422` when it refuses them, `503` when it cannot be reached);
  they are stored encrypted under the master key, re-encrypted by `--rotate-secrets`, and only ever shown by the last
  four characters of each secret. Live credentials are refused outside production, and a sandbox's in production,
  where the company's keys say which. One active account per company; it goes last in every payment order it can
  serve (cards in BRL and USD in this release), and its notification address is shown to register at the company.
  `GET /api/payment-companies` lists the companies and the credentials each asks for: Stripe only, for now.
- Ordering the payment accounts (UC-09, moneta-docs#10): `GET /api/sellers/{sellerId}/payment-orders` for any member
  lists the orders this release keeps, cards in BRL and in USD, each with its active accounts first to last;
  `PUT /api/sellers/{sellerId}/payment-orders` lets an Owner of an active seller set one or more of them. Each order
  given must list every active account that serves it, once: an unknown, removed, repeated or unsuitable account, one
  left out, or an account connected or removed meanwhile is a `400` that names it. Each order that changed is kept in
  the change history with its accounts before and after.
- Replacing and removing a payment account (UC-10, moneta-docs#11), for Owners of an active seller:
  `PUT /api/sellers/{sellerId}/payment-accounts/{id}/credentials` takes new credentials, webhook secret included, and
  checks them as a connection does; the old ones stay unless the company accepts the new ones (`422`, or `503` when
  it cannot be reached). What the account serves follows the new credentials, and its orders with it.
  `DELETE /api/sellers/{sellerId}/payment-accounts/{id}` takes the account out of the list and every payment order; it
  is kept, removed, for the payments made through it, and its company can be connected again. Either answers `404`
  for an account the seller does not have active. Both are recorded in the change history, never by value.
- Products (UC-16, moneta-docs#14): `GET /api/sellers/{sellerId}/products` for any member, archived ones included;
  `POST` to create a plan or a one-off product with a name of at most 200 characters and an optional description of
  at most 2000, `PUT …/products/{id}` to change its name and description, and `POST …/products/{id}/archive`, for
  Owners and Admins of an active seller. A product's kind never changes (`400`); archiving one again changes nothing.
  Each change is kept in the change history. A new `product` table.
- Prices (UC-17, moneta-docs#15): `POST /api/sellers/{sellerId}/products/{id}/prices` prices a product that is not
  archived, in BRL, USD or both (whole minor units, greater than zero); a plan's price is `Monthly` or `Yearly`, with
  an optional trial of 1 to 365 days and a per-seat setting, and a one-off product's price has none of those.
  `PUT /api/sellers/{sellerId}/prices/{id}` replaces its terms until a checkout has used it (`409` after), and
  `POST …/prices/{id}/archive` archives it, for Owners and Admins of an active seller. The products list now carries
  each product's prices. Each change is kept in the change history. A new `price` table.
- Coupons (UC-18, moneta-docs#16): `GET /api/sellers/{sellerId}/coupons` for any member, archived ones included;
  `POST` to create one, and `POST …/coupons/{id}/archive`, for Owners and Admins of an active seller. A coupon has a
  code of at most 50 letters, digits, hyphens and underscores, unique in the seller ignoring case (`409`, archived
  coupons' codes included); a percentage or a fixed amount in BRL or USD; a duration of once, a number of periods or
  forever; and optionally an expiry, a limit of uses and the products it applies to. Coupons never change; archiving
  one again changes nothing. Each change is kept in the change history. New `coupon` and `coupon_product` tables.
- Integrations and API keys (UC-13, moneta-docs#17): `GET /api/sellers/{sellerId}/integrations` for any member,
  each live integration with its active keys' prefix, creation and last use; `POST` to create one, with a name unique
  among the seller's integrations ignoring case (`409`); `DELETE …/integrations/{id}`, which revokes its keys;
  `POST …/integrations/{id}/api-keys`, whose answer holds the key, shown that once; and
  `DELETE …/api-keys/{keyId}` to revoke one, for Owners and Admins of an active seller. Keys start `mk_`, are kept as
  their SHA-256 and a 12-character prefix, any number are active at once, and the App API now accepts them and
  refuses a revoked key, or a deleted integration's, from the next request on. A key's last use is recorded, to the
  minute. Each change is kept in the change history, without keys. New `integration` and `api_key` tables.
- Webhook endpoints (UC-14, moneta-docs#18): `PUT …/integrations/{id}/webhook-endpoint` sets an `https` address,
  answering `201` with the signing secret (`whsec_` and 32 random bytes, Standard Webhooks) the first time, shown that
  once, and `200` keeping the secret when only the address changes; `POST …/webhook-endpoint/secret` replaces the
  secret, the old one signing nothing more; and `DELETE …/webhook-endpoint` removes it, for Owners and Admins of an
  active seller. The secret is stored encrypted and moves to a new master key with `--rotate-secrets`; the
  integrations list shows each endpoint's address, never its secret; deleting an integration removes its endpoint.
- Events delivered to apps (UC-15, moneta-docs#19): events of the §5.9 types are recorded with the change they report,
  with a delivery to each of the seller's integrations that has an endpoint; the `deliver-webhooks` scheduler job
  claims the due ones with `FOR UPDATE SKIP LOCKED`, POSTs the event signed under Standard Webhooks (`webhook-id`,
  `webhook-timestamp`, `webhook-signature`) to public addresses only, without following redirects, and retries a
  non-2xx answer or none after 1 min, 5 min, 30 min, 2 h, 5 h, 10 h, 14 h, 20 h and 20 h before giving it up; a
  deleted integration or removed endpoint stops its retries. `GET …/integrations/{id}/deliveries` lists the latest
  100 for any member, and `POST …/integrations/{id}/events/{eventId}/resend` queues an event again, with its same
  identifier, for Owners and Admins (`202`).
- The App API's first endpoints (UC-19, moneta-docs#20), under `/api/v1` with an API key: `GET /products` lists the
  products and prices not archived, each price with one amount per currency; `POST /checkouts` opens a checkout for a
  price, a quantity (above 1 only per seat), a coupon code, the customer (by id or email), the app's reference, metadata
  (at most 20 entries), an expiry within 24 hours and `https` return addresses, answering `201` with the checkout and
  the address of its page. An `Idempotency-Key` header makes a repeat within 24 hours return the first checkout, and a
  different request under it get `422`. A suspended seller's apps get `403`. Opening a checkout freezes its price.
- The checkout page's API (UC-20, moneta-docs#21), under `/api/checkouts/{id}` without signing in: anyone with a
  checkout's address reads it, gives the customer's email, name, billing country and, in Brazil, CPF or CNPJ (required
  when the seller issues invoices), which set the currency (BRL in Brazil, USD elsewhere) and the total, and types or
  removes a coupon when the seller allows it. `POST card-entry` returns the card fields of the first active card
  account in the seller's order for the currency, and `POST payments` pays with the card they gave: `200` when paid,
  `202` while the bank asks the customer to confirm (then `POST refresh` reads it back) or the company has not settled,
  `402` for a declined card or a Brazilian card on a USD checkout, which may be tried again until the checkout expires,
  and `503` when the company did not act. A paid plan starts its subscription, in its trial when the customer has not
  had one for that product (the card saved without a charge), with the card as its default method; a one-off product's
  bill is paid. The coupon counts a use, and the apps get `checkout.paid` with `subscription.created` or `bill.paid`,
  or `checkout.failed`. Two payments of one checkout at once take one. New tables: `subscription`, `bill`,
  `bill_line`, `payment` and `payment_method`.
- Card fallback, unknown outcomes and the payment companies' notifications (UC-20, moneta-docs#21). A card account
  that fails a checkout without acting (unreachable, or answering with an error of its own) is not used for it again:
  `POST payments` answers `503` asking for the card again, and `POST card-entry` returns the next account of the
  seller's order, or `503` when none is left; a decline never moves to another account. A payment whose outcome the
  company left unknown keeps the checkout waiting until the new `settle-payments` scheduler job finds it by its
  reference, two minutes after it started: a payment found completes or fails the checkout, and none found counts as
  the account failing. `POST /webhooks/{company}/{paymentAccountId}` takes each account's notifications, verified by
  the company's signature under the account's webhook secret (`400` and nothing changed when it fails), and applies
  each event once, by the company's id for it: a payment or a saved card settles the checkout waiting for it, reading
  the confirmation back from the company. New table `company_notification`, and `checkout.failed_account_ids`.
- Renewals (UC-26, moneta-docs#27): the new `renew-subscriptions` scheduler job bills each subscription's next period
  when its period or trial ends, at the price and quantity scheduled for it and less the coupon while it lasts, and
  charges the default card and then the backup at once, each at the account that saved it. A paid bill renews the
  subscription (`bill.paid`, `subscription.renewed`); when no card pays it, each failed charge sends
  `payment.failed`, the subscription becomes PastDue (`subscription.past_due`) and the customer is emailed the bill's
  pay link. A charge whose outcome is unknown holds the bill until `settle-payments` or the company's notification
  settles it. The job also sends `subscription.trial_ending` three days before a trial ends, emails a reminder seven
  days before a yearly renewal, and ends the subscriptions set to cancel at their period's end
  (`subscription.canceled`). A suspended seller's subscriptions wait for the seller's reactivation. New columns
  `subscription.renewal_reminded_for` and `subscription.trial_ending_announced_at`, and one renewal bill per
  subscription and period.
- Retries, suspension and the end of an unpaid subscription (UC-27, moneta-docs#28): `renew-subscriptions` retries a
  failed renewal 1, 3 and 7 days after the first failure, on the default card and then the backup; a retry that pays
  makes the subscription Active again (`subscription.reactivated`). A bill still unpaid 14 days after its due date
  suspends the subscription (`subscription.suspended`, no access) and emails the customer the pay link; at the end of
  the seller's suspension period the subscription is canceled and its open bills voided (`subscription.canceled`). A
  charge whose outcome is unknown holds the next retry and the cancellation until it settles; a suspended subscription
  whose charge is then paid starts a new period on the day of payment. Nothing runs for a suspended seller. New columns
  `bill.attempts` and `bill.next_retry_at`, and one payment per bill, attempt and card.
- Opening the customer area from an app (UC-37, moneta-docs#34): `POST /api/v1/customers/{id}/session-links` with an
  optional `returnUrl` answers `201` with a link (`url`, `expiresAt`) to the UI's `/customer-area/link/<token>` that
  works once, within `MONETA_CUSTOMER_LINK_MINUTES` (15); only the token's SHA-256 is stored, so the request is not
  idempotent. `POST /api/customer-area/sessions`, anonymous and rate-limited, opens the customer's session from the
  token, once even for two requests at once, and answers `410` for a used, expired or unknown link alike. The session
  token is a JWT Moneta signs with `MONETA_CUSTOMER_SESSION_SIGNING_KEY` (the previous key accepted during a
  rotation), bound to its session by its hash; a session idle for `MONETA_CUSTOMER_SESSION_IDLE_MINUTES` (30) ends.
  New tables `session_link` and `customer_session`.
- Signing in to the customer area by email (UC-38, moneta-docs#35): `POST /api/customer-area/{sellerId}/links` with an
  `email`, anonymous, answers `202` with one message whether or not the email is one of that seller's customers, and
  emails a customer a sign-in link through Hermes, in Portuguese for a customer in Brazil and in English otherwise; the
  link works once, within 15 minutes. `400` for an invalid address; `429` with `Retry-After` when one email was asked
  for more than `MONETA_RATE_LIMIT_TARGET_PERMIT_LIMIT` (5) times in the window, whatever the seller. Session links now
  name their seller (`?seller=<id>`), so a page whose link no longer works can offer to email another.
- The customer area's records (UC-39, moneta-docs#36), for a customer session alone (`403` for any other caller):
  `GET /api/customer-area/subscriptions` with each subscription's plan, price, quantity, coupon, next charge date and
  amount, scheduled change and payment methods; `GET /api/customer-area/bills` with each bill's lines and payments;
  `GET` and `PUT /api/customer-area/details` for the customer's name, billing country and CPF or CNPJ, `400` naming an
  invalid field, the subscriptions keeping their currency; and `DELETE /api/customer-area/session` to sign out. A
  customer reaches their own records only.
- `MONETA_CLOUDFLARE_PROXIED`: behind Cloudflare's proxy, the rate limits count the visitor Cloudflare reports
  instead of its edge address, which unrelated visitors share, as heimdall-api's `HEIMDALL_CLOUDFLARE_PROXIED` does.
- Plan and seat changes (UC-28, moneta-docs#29), by the customer (`POST /api/customer-area/subscriptions/{id}/change`,
  with `GET /api/customer-area/subscriptions/{id}/prices` to choose from), the app
  (`POST /api/v1/subscriptions/{id}/change`, `PUT` and `DELETE /api/v1/subscriptions/{id}/coupon`, idempotent) and an
  Owner or Admin (`POST /api/sellers/{sellerId}/subscriptions/{id}/change`, price, seats and coupon at once). A price
  that costs more per period, or more seats, applies at once and charges the prorated difference on the default card,
  rounded to the nearest minor unit, a percentage coupon taking its share; moving from monthly to yearly starts a year
  that day, less the unused part of the month. A cheaper price, fewer seats or a shorter interval waits for the
  renewal. A trial changes at once and bills nothing. A declined charge changes nothing (`402`); one confirmed later
  applies the change then. A coupon set applies from the next bill, replacing any other. Change bills record the terms
  they pay for (`bill.change_price_id`, `change_quantity`, `change_starts_period`), and a subscription has one open
  change bill at most. Events now carry `scheduledPriceId` whenever a change is scheduled.
- Cancelling a subscription, and undoing it (UC-29, moneta-docs#30): `POST
  /api/customer-area/subscriptions/{id}/cancel`, `POST /api/v1/subscriptions/{id}/cancel` (with an `Idempotency-Key`)
  and `POST /api/sellers/{sellerId}/subscriptions/{id}/cancel` (Owner or Admin) take `timing`, `AtPeriodEnd` by default
  or `Immediately`. At the period end the subscription keeps its access and the renewal job ends it; at once its open
  bills are voided, the app gets `subscription.canceled` and the customer an email. A suspended subscription is canceled
  at once whoever asks, a canceled one is refused with `409`, and one whose payment is being confirmed is answered `409`
  until it settles. The matching `.../uncancel` endpoints undo a cancellation at the end of the period until the period
  ends.
- Paying an overdue bill (UC-30, moneta-docs#31): the pay link in the customer's email opens `/api/bills/{id}`, which
  anyone holding it reads and pays by card without signing in, as a checkout is paid: `POST .../card-entry` loads the
  card fields from the first card account of the seller's order that has not failed the bill, `POST .../payments` pays,
  and `POST .../refresh` reads back the bank's step. In the customer area `POST /api/customer-area/bills/{id}/payments`
  pays with a saved card, and each bill says whether it is `payable`. A paid bill makes a PastDue subscription Active
  again, and a Suspended one Active with a new period from that day. The customer's own payments never count as retries
  and never fall back to the subscription's cards; one at a time awaits its outcome per bill, a bank step left for a day
  is given up, and one the company confirms after the bill was paid another way is owed back. Bills keep the current
  card attempt (`bill.pay_account_id`, `pay_attempt_key`, `pay_confirmation_id`, `pay_failed_account_ids`).
- Adding a card and choosing a subscription's methods (UC-31, moneta-docs#32): in the customer area `POST
  /api/customer-area/payment-methods/setups` starts adding a card for a subscription, in its currency, with the card
  fields of the first card account of the seller's order, `POST .../setups/{id}/card-entry` loads them from the next
  account when one failed, `POST /api/customer-area/payment-methods` saves the card as the company's tokens, and `POST
  .../setups/{id}/refresh` reads back the bank's step, which the company's MethodSaved and MethodSaveFailed
  notifications also settle. `GET /api/customer-area/payment-methods` lists the saved methods, and `PUT
  /api/customer-area/subscriptions/{id}/methods` sets the default and an optional, different backup, refusing a card
  issued in Brazil for another currency and a card whose account takes no payments in it. Cards being added are kept in
  the new `method_setup` table.
- Removing a payment method (UC-32, moneta-docs#33): `DELETE /api/customer-area/payment-methods/{id}` stops charging a
  saved card at once and removes it at its company; when the company cannot be reached, the new `remove-saved-methods`
  scheduler job tries again every 15 minutes. The company's MethodRemoved notification marks a card it removed unusable.
  Either way each subscription charging it first moves to its backup, when that can still be charged, or is left with no
  method, its next bill emailed with its pay link; one charging it second loses its backup. Removed cards leave the
  customer's list and can no longer be chosen. The `AddMethodRemovals` migration adds `removed_at`, `removal_due` and
  `removal_tried_at` to `payment_method`.
- A company's report that a saved card was updated (UC-31 AF-11, FR-PM-11), such as Stripe's card updater giving it a
  new expiry or number, is applied: Moneta reads the card at its company and stores its new brand, last four digits,
  expiry and issuing country. A card the company no longer holds is marked unusable, moving its subscriptions as
  UC-32 AF-01 does; when the company cannot be reached, the notification is answered 503 for the company to send it
  again. Built on `ArturRios.Billing.Gateway` 0.2.0's `GetSavedMethodAsync`.
- Refunding a payment (UC-34, moneta-docs#38): `POST /api/sellers/{sellerId}/payments/{id}/refunds`, for Owners and
  Admins, refunds `amount`, or whatever remains, through the account that took the payment: 201 once refunded, 202
  while the company confirms it. 400 for an amount of zero or less or past what remains, 409 while another refund of
  the payment is unsettled, 422 past a Pix payment's 90 days or when the company refuses it, 503 when the company
  could not be reached and nothing was refunded. The company's refund events settle a Pending refund, and fail a
  succeeded one when the bank returns it; the app gets `refund.succeeded` or `refund.failed`, the customer an email
  when the money is returned, and a member's refund enters the change history. A refund whose answer was lost is asked
  again with the same idempotency key, every 5 minutes for 23 hours. The `settle-refunds` job also refunds in full a
  payment confirmed after its checkout ended (FR-CK-30). `GET /api/customer-area/bills` lists each payment's
  `refunds`. The `AddRefunds` migration adds the `refund` table.
- Receipts (UC-36, FR-IV-03, FR-IV-04): the `issue-receipts` job gives every paid bill a receipt, numbered in sequence
  within its seller, keeping the seller's, the customer's, the bill's and the payment's data as of payment, and emails
  it to the customer in Portuguese or English. `GET /api/customer-area/bills` names each bill's receipt, and
  `GET /api/customer-area/receipts/{id}` answers it, `404` for another customer's. The `AddReceipts` migration adds the `receipt` table.
- Customers (UC-40, moneta-docs#41). The App API creates a customer with `POST /api/v1/customers` (idempotent; 409
  when the seller already has the email in any case, 400 naming an invalid field), finds them by `email` or
  `reference` with `GET /api/v1/customers`, and reads one with their subscriptions, bills and payments at
  `GET /api/v1/customers/{id}`. In the seller area, members search customers by part of their email, name or reference
  (`GET /api/sellers/{sellerId}/customers?search=`) and open one, with their bills, payments and refunds
  (`GET .../customers/{id}`); an Owner or Admin downloads everything kept about them as one JSON file
  (`GET .../customers/{id}/export`, 403 for a Viewer). Another seller's customer is answered 404 everywhere.
- Deleting a customer's personal data (UC-41, moneta-docs#42): `POST /api/sellers/{sellerId}/customers/{id}/erase`,
  for an Owner or Admin on the customer's request, cancels their subscriptions at once, removes their saved methods at
  the companies (retried by the removal job while a company cannot be reached), erases their name, email, tax number
  and reference along with the copies their checkouts hold, and sends the app `customer.deleted`. Their bills,
  payments, refunds and receipts are kept. 409 when already deleted or while a payment of theirs is being confirmed.
- Deleting records past their retention (UC-42, moneta-docs#43): the `delete-expired-records` job, once a UTC day,
  deletes each seller's bills (with their lines, payments, refunds, receipt and checkout) once every one of them was
  made before 1 January of the year the seller's retention period reaches back to, the change history entries from
  before it, and the customers created before it who have no bill, subscription or saved method left. Open bills are
  kept. A transaction-scoped advisory lock per seller keeps two scheduler instances from sweeping the same seller.
- Reports in the seller area (UC-43, moneta-docs#44), for every member, over periods of UTC days (`from`, `to`; a
  period ending before it starts is 400): `GET /api/sellers/{sellerId}/reports/charged` (charged, refunded and kept per
  currency, `by=Day` or `Month`; by default the last 30 days), `.../reports/failures` (the payments that failed in the
  period, and the subscriptions PastDue or Suspended now) and `.../reports/due` (the open bills due and the renewals of
  the subscriptions not canceling, per currency; by default today and the next 29 days).
- The seller's change history (UC-44, moneta-docs#45): `GET /api/sellers/{sellerId}/history`, for every member, newest
  first and at most 200 entries (`more` when older ones match), filtered by `kind` of record, `member` (a Heimdall
  identity) and days `from` and `to` (UTC); an unknown kind or a period ending before it starts is 400. Each entry
  names who made the change (with their name and email while they are a member), the record, and its values before and
  after. Members' subscription changes are now recorded too: cancellations, undone cancellations, and changes of price,
  seats or coupon, with the bill a change charged.
- Disputes (UC-35, moneta-docs#39): a company's dispute on a payment its account took is recorded Open, under the company's dispute id
  and for the payment's amount, and the seller's Owners and Admins are emailed and its apps get `dispute.opened`. Its
  outcome marks it Won or Lost (`dispute.closed`); one whose opening never arrived is recorded and closed at once. A
  lost dispute suspends the subscription the payment paid for (`subscription.suspended`). `GET
  /api/sellers/{sellerId}/disputes` lists them for every member, open ones first, at most 200, each with `companyUrl`,
  Stripe's dashboard page where it is answered. The retention job deletes a bill's disputes with it. References
  `ArturRios.Billing.Gateway` and `ArturRios.Billing.Stripe.Gateway` 0.3.0.
- Refunds within 7 days (UC-33, moneta-docs#37): `POST /api/customer-area/payments/{id}/refund` refunds one of the
  customer's payments in full, through the company that took it, within 7 days of it, and cancels at once the
  subscription it paid for; 201 when the company refunded it, 202 while it confirms. A payment 7 days old or more, or
  paid outside a company, is 409 with a message to ask the seller; so is one disputed, already refunded, or whose
  subscription has a payment being confirmed. Each payment of `GET /api/customer-area/bills` says how it may be
  refunded in `refundOption` (`Automatic` or `AskSeller`, or none).
- `GET /api/v1/subscriptions/{id}`, listed in the App API's endpoints (§5.9) but not served: an app reads a
  subscription of its seller, with whether it gives access (FR-EV-13); 404 for another seller's.

### Removed

- `MONETA_EMAIL_FROM_ADDRESS`: Hermes sends every message from the sender of the client the API key belongs to, so
  the setting was checked but never used. An environment that still sets it starts as before.

### Fixed

- Without `MONETA_TRUSTED_PROXIES`, `X-Forwarded-For` was believed from any caller, who could choose the address it
  was rate limited under; it is now ignored.
- Asking for a customer area sign-in link answered more slowly for a customer's email than for an unknown one, since it
  waited for Hermes to take the email, so the time of the answer told whether an email was a customer's (UC-38 AF-01).
  The email is now saved and handed to Hermes in the background after the answer, by the new hosted
  `BackgroundEmailSender`; the sending job still sends what it does not reach.
