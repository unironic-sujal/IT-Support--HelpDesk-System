# HelpDesk IT Support

IT Support HelpDesk: Angular 22 front end, ASP.NET Core (.NET 10) API, SQL Server.
Built solo as a training project (Batch 2027).

## Status

Sprint 1 (sign in, raise a request, see it) is complete: login with lockout and rate limiting, JWT, role-based
routes, request creation with priority and history, and Playwright API and UI tests that run in CI.
Sprint 2 is complete. The API has the status workflow (valid transitions, 409 for the rest, concurrent-edit
protection), reopen, priority changes with a reason, an SLA clock that pauses while a request is on hold,
comments and internal notes, and automatic assignment to the least busy Assignee. The screens are in place too:
the Assigned Requests queue (most urgent first, with live SLA text, tabs with counts for each status, at risk and
overdue, and a "Requester replied" mark when a question asked on hold has been answered) and the request workbench with start, hold,
resume, resolve, reopen, priority change, and the conversation with internal notes.
Emails go out for a new request, an assignment, every status change, a resolution (with the resolution comment),
a reopen, and to the Admins when no Assignee is available. When support puts a request on hold to ask the Requester a
question, the Requester gets "Support needs your reply" (with the question) instead of a routine status change, and the
same line in the bell. They are sent in the background, so a mail problem is
logged and never breaks the action. Open them in smtp4dev.
Admins have an Assignee Routing screen (who handles which sub-category, who is available) and can assign or reassign
a request from its page. The screen lists the people, with search, filters and pages, below a summary of how many of them can take each
sub-category. Availability is a menu in the row that saves at once and can be undone; what somebody handles is edited in a side panel,
which warns when a sub-category would be left with nobody. Each save sends only that person and only what changed. An Assignee sees both at the top of their own queue, without being able to change them. Sprint 3 is complete. It added All Requests: every request in the system with quick views
(Unassigned, Waiting for Approval, Overdue) and counts, filters for assignee, status, priority, sub-category and
dates, and a shortcut to assign or reassign. A request that is still on hold although the Requester has answered carries the same
"Requester replied" mark as in the Assignee's queue, and a "Requester replied" tab lists them all (it is there while there are any).
VPN Access and Account & Access requests now wait for approval: the request form has the VPN fields (start date,
1 to 3 months, business justification), the request is held as "Waiting for Approval" with no Assignee and a stopped
SLA clock, the reporting manager (or an Admin when there is none) is recorded as the approver and emailed, and the
Requester is told it was sent for approval.
The approver decides on the Pending Approvals screen (a menu link with a count, shown to managers and Admins) or on the
request page. Approving starts the work: the request goes to an available Assignee, the SLA clock starts and the
Requester is emailed. Rejecting needs a reason, closes the request, tells the Requester, and a rejected request cannot be
reopened. An Assignee can also hold a request for an Admin's approval; approving resumes it with the same Assignee.
What the Assignee wrote when asking is kept on the approval, with who asked: the approval card on the request page, the
Pending Approvals screen and the approver's email all show it, instead of the Requester's original text.
Each comment also remembers where it came from: a reply someone typed, or the words that went with a hold (and its reason),
a resolution, a rejection, an approval (the approver's optional note) or a reopening (the reason), so the conversation can
show a status change as one. An approval without a note, or a hold without a message, adds nothing to the conversation.
On the request page the conversation reads like a chat: what you wrote sits on the right, what others wrote on the left,
one person's messages in a row are grouped, and each day has a divider. A hold, a resolution or a rejection that came with
words is a card of its own, with who did it and, for a hold, why, so it is not mistaken for a reply. Ctrl + Enter sends. The
hold form asks for what its reason needs: a message to the requester, an update, or why approval is needed.
The request history is a timeline, newest first, with a heading for each day. Each line says what happened in words (not the
stored codes), with an icon for the kind of moment: a hold says why and, when work resumes, how long it lasted; an approval
request names who was asked; a priority change says whether it was raised or lowered and what it was; things the system did
itself are marked Automatic. Every line the API sends is shown: the history is the record, so nothing is hidden or merged.
When an approved VPN request is resolved, its expiry date is set from the start date and the number of months.
An approval nobody has decided after 2 working days (Monday to Friday, both settings in the database) gets one reminder
email to the approver, sent by a background job that checks every 5 minutes and never sends it twice. The Pending
Approvals card shows a "Waiting too long" flag from the same moment.
A question that support asked the Requester and that is still unanswered after 2 working days (setting
`Reply.ReminderAfterWorkingDays`) gets one reminder, as an email with the question and as a bell line, from the same
background job. A Requester who has written on the request since the question is not reminded, and a later question on the
same request is reminded again.
The Assignee of a request gets one warning when it becomes at risk (80% of its SLA target used, setting `Sla.AtRiskPercent`)
and one when it becomes overdue, each as an email and a bell line from the same job. A request on hold is not warned about
while its clock is stopped. A request that is handed over warns its new Assignee, and a changed priority has a new deadline,
so it can be warned about again. Requests that were already late when this was added were recorded as warned, so an upgrade
does not send a burst of old warnings.
Only an Admin assigns a request, so an Assignee who has the wrong one uses "Ask to reassign" on the request page and says why.
Every Admin gets an email and a bell line, and the request shows under "Reassign asked" on All Requests (a tab that is there
while anyone asks) and on the Dashboard. The Admin reassigns it as usual, or leaves it where it is with an answer that is
emailed to the Assignee. Until then it stays with the Assignee, who can take the question back, and the SLA clock keeps
running. One question can be open per request; resolving the request ends it. The reason and the answer are in the history for
support staff only: the API never sends them to the Requester or an approver.
Files can be attached on the request form and later on the request page (up to 5 files, 5 MB each; PNG, JPG, JPEG, PDF,
TXT or LOG). The type is checked from the contents in the browser and again on the server, a file name is cleaned of
path characters, and the bytes are stored outside the web root under a random name in the `uploads` volume, so they
survive a restart. There is no public link: a download goes through the API, which checks access to the request.
A file can be removed by the person who added it, until the request is resolved, and by an Admin at any time, so a
screenshot that shows a password can always be taken out. Removing deletes the bytes from the volume and frees the place
in the five file limit; the request history keeps one line (who removed which file, and who had added it), and each
upload leaves a line too. On the request page, each file the signed-in person may remove has a Remove button that asks
first; the server says which files those are, so the screen never repeats the rule.
The Admin Operations Dashboard (the Admin's landing page) has two tabs, each with its own address. "Right now"
(`/dashboard`) is the situation now: all open outages
in one red bar (the most urgent one in full, a button opens the whole list, most urgent first), click-through counts for
open, unassigned, overdue, at risk, on hold, "requester replied", reopened, resolved and "approval waiting too long" requests (each equals the
total of the list it opens), how the open queue stands against its SLA clocks, counts by status and priority, the workload
per Assignee (busiest first) and VPN access that ends within 14 days. None of this depends on the range. "Trends"
(`/dashboard/trends`), which a choice of 7, 30 or 90 days (or two dates, by day or by week) governs, has: requests raised and resolved, the
share resolved within their SLA target, the average time to resolve and the Requesters' satisfaction, each set beside the
stretch of equal length just before it (`GET /api/admin/reports/volumes` returns both), a chart of raised and resolved
per day or week that reads with the pointer, with the arrow keys or as a table, and a bar per sub-category. Under them are
the AI help: the Digest card and the line of how much the AI features were used. The Dashboard link in the menu stays lit on
both tabs.
Admins also manage people on the Users screen: create a user with a role, department, reporting manager and a first
password (checked against the password rule, with a generator), edit them, deactivate or reactivate them, unlock a locked
account and set a temporary password. A first or temporary password is only for the first sign-in: the person has to
choose their own before anything else works, and setting one signs them out everywhere else. The web app shows a
"Set a new password" screen at that first sign-in that cannot be skipped (Sign out is the only other way out), the Users
list marks people who have not chosen one yet, and the key button in the top bar lets anyone change their own password. Someone who has forgotten
their password uses "Forgot your password?" on the sign-in page: they type their email and always see "If an account uses it, we have sent a link"
(the page cannot be used to find out who has an account), and the link in the email opens a screen to choose a new password. The link works once, for 30
minutes, and a link that is used up, has run out or is not complete says so and offers a new one. Nobody is deleted: an
inactive person cannot sign in, and a live session ends at once, but their requests and history stay. An Admin cannot deactivate or demote themselves, a person who still has open
requests or an approval waiting for their decision cannot be deactivated or moved to another role, and manager loops are
refused. Every change is written to an audit trail (who, what, when; never a password), shown in the edit dialog.
Users and Sub-categories are the two tabs of System Management (menu link "System"). On the Sub-categories tab an Admin
adds, edits and deactivates sub-categories: name (unique, any letter case), description, default priority (High, Medium or
Low; Critical is never a default), minimum priority (a default lower than the minimum is refused with a clear message),
whether approval is needed, and the request form's rules (asset tag and device type hidden, optional or required, the
system or application, the VPN fields). An outage sub-category is locked to High and High. A changed default priority only
reaches new requests, because every request keeps its own priority and SLA target. A sub-category that requests use is
never deleted: "Delete" deactivates it, Requesters can no longer pick it, and it stays visible on the requests that
already use it. The category's name and description can be edited, and Requesters see them on the request form; the
category cannot be deactivated while it has active sub-categories. Catalogue changes go to the same audit trail and are
listed under "Recent changes". A new sub-category has no Assignees yet: link them in Assignee Routing.

The Audit log is the third tab of System Management. It lists every change an Admin made to an account or to the
catalogue (who did it, what, to whom, when, newest first) and can be searched and filtered by area, action and dates
(UTC days, both ends included). "Export CSV" saves the lines that match the filters (the newest 5,000 at most, and it says
when more matched). Text in the file that starts like a spreadsheet formula is prefixed with an apostrophe so Excel shows
it instead of running it. The log is read-only, never holds a password, and is for Admins only (`GET /api/admin/audit` and
`/api/admin/audit/export`).

Sign-in history is the fourth tab. It lists every attempt to sign in, newest first: when, the person and the address that was typed, how it
ended (signed in, wrong password, the wrong password that locked the account, refused while locked, no such account, inactive account), the
IP address and the browser. It is searched by name, email or IP address, filtered by result and dates (UTC days) and exported as CSV like the
audit log. It is for Admins only (`GET /api/admin/sign-ins` and `/api/admin/sign-ins/export`).

Everyone has a notification bell in the top bar. It shows how many lines are unread and, when opened, the latest ones,
newest first, with "Unread" and "All" views, "Show older" and "Mark all as read". A line is left for every email the
automation sends (new assignment, status change, resolution, reopen, approval asked and decided, reminder) and for every
comment: a reply from the Requester tells the Assignee, a comment from support tells the Requester, and an internal note
tells only the Assignee, never the Requester. The person who did the action is not told about it. Opening a line marks it
read and goes to the request. The badge asks the server every 30 seconds while the tab is on screen, and again after each
page change. Lines belong to one person: nobody can read or mark another person's (`/api/notifications`).

Once support resolves a request, its Requester is asked "How did we do?": 1 to 5 stars and an optional comment of up to 500
characters. They can change it while the request stays resolved, and reopening the request clears it so the next resolution
is rated afresh (the history keeps every rating). The Assignee and Admins see the answer on the request, the Assignee gets
a line in the bell, and the Operations Dashboard shows the average of the range chosen in its Trends. A request closed because its
approval was rejected is not rated, and nobody but the Requester who raised it can rate (`PUT /api/requests/{id}/rating`).

AI help is advice only and always sits behind a rule-based fallback. When a VPN request goes for approval, a summary of
the reason (at most two lines) is made once, saved with the approval and shown, labelled "AI-generated", on the approval
screen, in the manager's email and in the reminder, next to the original reason, which is never replaced. On the VPN form
"Check my reason" tells the Requester whether the reason is clear, with a tip; it never blocks the request, and the fixed
rules (10 to 500 characters, the three-month limit) stay in code.

A Requester can also describe the problem to an assistant instead of filling in the form. "Raise a Request" opens on the
chat ("Describe it to the assistant"; "Use the form" is one click away, and a link with a sub-category chosen opens the
form). The assistant works out the sub-category, asks at most two short questions at a time for what the sub-category
needs (asset tag, device type, system, or the VPN dates, months and reason) and keeps a draft card beside the chat: the
sub-category with the priority, SLA and approval it brings, the title, the description, the details so far and what is
still needed. "Review in the form" puts the draft in the normal form, with whatever is missing shown as a field error; the
Requester checks it, adds files and submits as usual. Someone who forgot a password is also told about
"Forgot your password?" on the sign-in page, in case it is the password of this help desk. The chat never creates a request and never chooses the priority,
which follows from the sub-category. The model only proposes: the code checks every value against the catalog (an active
sub-category, an asset tag of 3 to 20 letters, digits or hyphens, a known device type, 1 to 3 months, a start date that is
not in the past) and decides what is missing and whether the draft is ready. A chat holds at most 20 messages of 1,000
characters, and the browser sends the whole chat each turn because the server keeps nothing between turns
(`POST /api/ai/intake`, Requesters only).

An Admin who assigns or reassigns a request can press "Suggest an assignee". The ranking is plain rules, so it can be
explained: among the Assignees who are available and linked to the sub-category, the one with the fewest open requests
comes first, then the fewest overdue, the most similar requests resolved in the last 90 days, the better average rating
(counted once there are 3 ratings) and whoever was given work longest ago. The pick is never the person who already holds
the request, and an Assignee who is unavailable or not linked is listed, marked, and never picked. Someone who asked to have this
request taken off them, and did, is treated the same way for this request. "Why? Show the numbers"
shows the figures for everyone. The AI only words a one-sentence reason for the first three; a sentence that uses a number
it was not given is replaced by a template. The suggestion only fills in the Assignee list: the Admin still presses Assign
(`GET /api/requests/{id}/assignee-suggestions`, Admin only; 409 for a resolved request).

An Assignee or an Admin who changes a priority can press "Suggest a priority" (US-11.5). The model does not choose the
priority. It reads the request and what the Requester wrote after it and answers four yes or no questions: is the work
blocked, are several people affected, is there a deadline, is there a workaround or is it "not urgent". A later message overrules an earlier
one, so "it works again" takes back "I cannot work". The code turns the
answers into a priority: it starts from the priority the sub-category gives a new request, moves up one step for each sign
of urgency (two at most; a pile-up of 3 or more other open requests for the same sub-category in the last 24 hours counts as
one sign, unless this request is older than that or its sub-category needs an approval) and down one for a workaround, and never goes below what the sub-category allows (an outage stays High or above).
It never argues against a person's own choice: a request someone already made as urgent as the signs say, or more, is
left alone. The reasons on screen are sentences made by the code, so no text of the model reaches the screen, and a text that
gives orders can only flip one of the four answers. Internal notes and staff replies are never sent. "Use High" only fills in
the priority and a reason; the person still presses "Update priority" (`GET /api/requests/{id}/priority-suggestion`,
Assignee or Admin only; 409 for a resolved request; nothing is shown when no change is suggested).

Two more helps sit on the conversation of a request, for the Assignee and the Admin only. "Catch me up" (shown from three
messages on) gives up to three short lines on what the conversation says and whose turn it is, which the code works out from the
status, the hold and who wrote last (`GET /api/requests/{id}/catch-up`; 409 while
nobody has written). It reads the last 30 messages, internal notes included, because its reader is staff and it is shown
to nobody else. "Draft a reply" (`POST /api/requests/{id}/reply-draft`, optional hint of up to 300 characters) puts a draft of
a public reply in the reply box; it reads the public conversation only, so nothing from an internal note can reach a text the Requester will read. It is told where the request stands (waiting for an answer, answered, reopened,
resolved), so the draft fits. The model writes the body only. The code adds the greeting ("Hi Ravi,") and the sign-off
("Thanks," and the sender's first name), and a line or reply that holds a made-up placeholder such as `[Your name]`
is thrown away for the rule-based one. Nothing is posted by the AI: the person reads the draft, changes it and posts it, and
a draft posted as a public reply counts as used (`draftInteractionId` on the comment). Both say where they came from
("AI summary", "Basic summary", "AI draft", "Basic draft") and the summary is thrown away when the
conversation or the request changes.

The Trends tab of the Operations Dashboard has a "Digest" card for the Admin (`GET /api/admin/reports/digest?days=7` or `30`, Admin only; any other
length is a 400). The Admin asks for it, so nothing is written by itself. The code works out the numbers from grouped queries, the same figures the
dashboard shows. For the period, each against the period before: requests raised and resolved, the share resolved within their
deadline, the average time to resolve, the ratings and the busiest sub-categories, plus requests reopened, outages raised and the
busiest day. For the queue right now: open requests past or close to their deadline, open outages (and how many are past their
deadline), open requests of Critical or High priority, requests not assigned, on hold or waiting for approval (and how many
approvals have waited too long), requests still on hold although the Requester has answered, requests an Assignee asks to hand
over, and VPN access ending soon. The model is given those numbers and, when at least 3 ratings
have a comment, the newest 30 comments, redacted. It answers with a headline, up to 4 highlights (what changed most against the
period before), up to 3 things to watch (most serious first) and up to 3 themes of the comments. Every number it writes must be one of the numbers it was given (it may not add, round or compare to
make a new one), it may not name anyone, and it may not write a placeholder; an answer that breaks one of these, or that fails or
is slow, is replaced by a digest made from the numbers alone, which has no themes. A period with nothing in it is answered that
way without asking a model. The digest never ranks people and holds no workload per person: that stays on the workload table.
"Show the numbers" opens the figures the words were made from, so every claim can be checked. The card says where the words came
from ("AI digest" or "Basic digest"). The switch is `Ai.DigestEnabled`.

The Assignee has a queue assistant: an "Ask the assistant" button at the bottom right of every page opens a chat about their own
work (`POST /api/ai/assistant`, Assignee only; an Admin or a Requester gets a 403). It can answer what needs attention first,
what is on hold and whose turn it is (a requester who has answered a question makes it the Assignee's turn again), which
requests have new messages or were assigned today, which are overdue or at risk, whether a requester says a request is fixed while
it is still open, which ones the Assignee asked to have reassigned, whether new requests come to them and for which sub-categories,
what a rating said, and how the help desk works. It only reads: it
cannot change a request, send a message or look at anyone else's queue. The code works out the facts and the model only words them: the API
ranks the open requests by fixed rules (overdue, close to the deadline, priority, outage, a requester waiting for a reply, how long a
new request has waited, reopened, minus those on hold that wait for an approval,
a third party or an answer from the requester), counts them, and takes the last 3
messages of each, the requests resolved in the last 14 days with their ratings, and the deadline targets. Each request is given to the
model as a token such as `[REQ_3]`, never by its reference, and people as placeholders; the real references and names are put back in
the answer, and the cards under an answer (reference, title, priority, status, due time, a link) come from the database, not from the
model. If the question needs more, the model may ask once: for the whole conversation of up to 3 requests, or for older resolved requests
(up to 90 days); the API then looks again, still only at this Assignee's requests. A question that is not about the help desk (code,
general knowledge) is answered with a fixed refusal. An answer that is slow, fails, mentions a request or a name it was not given, writes
a reference of its own or is too long is replaced by a basic answer worked out by rules from the same facts, so the chat always answers
("AI answer" or "Basic answer" under each one). "Today" is the Assignee's own day, taken from the browser's UTC offset. The chat is kept
in the browser's session storage only (the last 40 lines, 10 of them sent with a question), is cleared on sign-out and is never stored
on the server; the `AiInteractions` table records only that a question was asked. The switch is `Ai.AssistantEnabled` and the time
limit is `Ai__AssistantTimeoutSeconds` (default 15).

The Requester has an assistant of the same kind (`POST /api/ai/requester-assistant`, Requester only; button "Ask the assistant" at the
bottom right, which steps aside on the New request page, where the Requester already has the intake chat). It answers about their own
requests: where each one stands and who has it, whether they have to do anything (support waiting for their information, a reply they
have not answered, a resolved request they can still rate), which are waiting for an approval and from whom, what was resolved lately
and whether they rated it, whether a resolved request can be reopened, and what each kind of request needs and how long support aims
for it. A Requester who is somebody's reporting manager can also ask which approvals wait for their decision (the answer names the
requests and, when asked about one, gives what the approval page shows: who asked, the reason, the VPN dates or the system, and the
note to the approver; it never recommends a decision, which is made on the Pending Approvals page). It also explains how things
work: adding and removing files, reopening, rating, emails and the bell, and changing or resetting the password. It works the same way as the Assignee's: the code ranks the requests (what
needs the person first, then what is late), counts them, takes the last 3 public messages of each, and gives the model tokens such as
`[REQ_3]` instead of references and names; the model may ask once for a whole conversation or older resolved requests, always from the
person's own requests; an answer that names a request it was not given, writes a reference of its own or is too long is replaced by a
basic answer from the same facts; a question that is not about the help desk is refused with fixed words. It never reads or repeats an
internal note of the support team (they are not loaded at all), cannot raise, change, cancel or reply to a request, and keeps its chat in
the browser's session storage only. When the person says they want something new ("I want to raise a new request", "my PC is not
working", "I need VPN access"), the answer says it cannot raise it and shows a "Raise a request" button under it that opens
`/requests/new`, where the intake chat takes over (the model sets `suggestNewRequest`; without a model the basic answer looks for the
same wishes and faults, and a question about requests the person already has never gets the button). The switch is `Ai.RequesterAssistantEnabled`; the time limit is the same `Ai__AssistantTimeoutSeconds`.

The Admin has an assistant that knows the whole help desk (`POST /api/ai/admin-assistant`, Admin only; the same "Ask the assistant"
button at the bottom right of every page; a Requester or an Assignee gets a 403). It only reads and guides: it cannot change, assign,
approve or resolve anything. It answers about requests, people, workload, routing, approvals, reports, ratings, the audit log, the
catalogue and the settings, and about how the product works (a built-in guide to the screens, the workflow, routing, the service
levels, approvals, reminders, passwords, files and the settings, which have no screen). Its answers carry link chips to the screens worth opening, such as
"All Requests: Overdue" or "Users: locked", that open the list already narrowed (All Requests, Users and the audit log all read their
filters from the address, so the same link also works from the page it points to); on a narrow screen following a link closes the chat.
Every question starts with an overview the code builds (the counts of open, overdue, at risk, unassigned and waiting requests, with
holds the Requester has already answered told apart, the requests an Assignee asks to hand over, each
Assignee's open, overdue and waiting work and ratings, the sub-categories nobody available can take, the oldest unassigned request, the
service level targets). Over up to 5 rounds the model may ask for more through 11 fixed read-only "looks" (requests, one request, a
person, users, routing, the catalogue, approvals, a report, ratings, the audit log, settings), at most 3 in a round and 8 in a question,
within `Ai__AdminAssistantBudgetSeconds` (default 45) in all and `Ai__AdminAssistantTimeoutSeconds` (default 15) for each round. A
look is a function in the API with a fixed shape: the model never gets database access, no look changes anything, and "What I looked
at" under the answer lists the looks that were made. People and requests are given to the model as placeholders and tokens
(`[NAME_3]`, `[REQ_3]`) and no email address or password is ever sent; the real names and references are put back in the answer
only after it has been checked, so the Admin reads real names. An answer that names a request or a person it was not given, writes a
reference of its own, asks for a look that does not exist or is too long is replaced by a basic answer from the same overview (the
basic answer also gives the card and the link of a request named in the question), a question that is not about the help desk is
refused with fixed words, and the links are built by the code from a fixed list of screens and filters, never from what the model
wrote. When the chat is empty the panel shows "Needs your attention" (`GET /api/ai/admin-assistant/attention`), made by rules from the
same figures with no model: unassigned requests, overdue and at risk, approvals waiting too long, sub-categories with open requests
and nobody available, people who are unavailable but still hold work, overloaded people, replies the Requester has not given,
answers that have left a request on hold for more than 24 hours, Assignees who ask to hand a request over,
low ratings, reopened requests, and password resets and deactivations in the last day. It keeps its chat in the browser's session
storage only. The switch is `Ai.AdminAssistantEnabled`.

What the AI may see: AI is called only from the API, never from the browser. For the summary, the reason check and the chat
it sees redacted text. Before anything leaves the API, web addresses, email addresses, IP addresses, phone numbers, long
numbers, asset tags and the full names of people in the directory are replaced by placeholders such as `[EMAIL_1]` or
`[ASSET_1]`, the same value always getting the same placeholder, and they are put back in what comes back, so the draft
holds the Requester's own asset tag. The chat also sends the list of sub-categories with their names, descriptions and
rules, and today's date. The assignee suggestion sends counts only (open, overdue, similar resolved, average rating), under
labels such as "Candidate A": no names and no text a person wrote. The priority suggestion sends the redacted title and
description and the Requester's last three messages (never an internal note or a staff reply), and the name of the
sub-category. The catch-up and the draft send the redacted title, description, status, sub-category and the last 30 messages,
each marked as the Requester, support or (catch-up only) an internal note, with the day and time and what a message went with (a hold, a resolution, a reopening). They also send whose turn it is and how often the request was reopened. The catch-up alone adds the approver (as a placeholder) and the redacted reason of a pending ask to reassign. The digest sends the figures and the redacted rating comments, with no name of anyone. The queue assistant sends the redacted conversation so far, the ranked list of the Assignee's own open requests (titles, priority, status, deadline and the last 3 messages, with the requester as a placeholder), the redacted reason of a pending ask to reassign, whether the Assignee is available and the names of the sub-categories they handle, and the recently resolved ones. The Requester's assistant sends the same kind of picture of the Requester's own requests (public messages only, the people involved as placeholders), the requests waiting for their decision as an approver (title, who asked as a placeholder, and the redacted reason, system and note to the approver) and the catalogue of kinds of request. The Admin's assistant sends the overview above and the result of each look, with every person as a placeholder, every request as a token, and free text (comments, rating comments, audit details) redacted like the rest; it never sends an email address. Nothing else is sent: no passwords, tokens or other requests.
Redaction is by pattern, so a name that is not in the directory, or a secret written in plain words, is not recognised;
tell people not to type passwords into the chat. The text is cleaned (control and invisible characters removed, length
capped), kept apart from the instructions (the conversation sits between markers and cannot close them), and the answer is
forced into a fixed shape and checked for length and markup, and a chat reply that does not ask a question while something is
missing is replaced by the assistant's own question, before it is used. A call that fails, times out (`Ai__TimeoutSeconds`, or `Ai__DigestTimeoutSeconds` for the digest, which has more time because it reads more) or answers badly uses the rule-based fallback, which interviews
and words the reasons without a model; the failure is logged without the text. The chat and the suggestion say where they
came from ("AI suggestion" or "Basic assistant" and "Basic suggestion"). The default provider is rule-based and needs no
key. The AI calls per client per minute are limited by `Ai__CheckRateLimitPerMinute` (default 20).

Each AI feature has a switch in the `AppSettings` table: `Ai.IntakeEnabled`, `Ai.AssigneeSuggestionEnabled` and
`Ai.WorkbenchEnabled` (the help for Assignees and Admins on a request: the priority suggestion, the catch-up and the reply draft) `Ai.DigestEnabled` (the Admin's digest) and `Ai.AssistantEnabled` (the Assignee's queue assistant) and `Ai.RequesterAssistantEnabled` (the Requester's assistant) and `Ai.AdminAssistantEnabled` (the Admin's assistant), all `true`. Like every setting it is read when the API starts, so change it and restart the API, for example
`UPDATE AppSettings SET Value = 'false' WHERE [Key] = 'Ai.IntakeEnabled'`. A feature that is off has no button or tab and
its endpoint answers 404. The Trends tab shows how much the help was used over the last 30 days ("AI help: chat
drafts and how many became requests, suggestions and how many were followed, priority suggestions and how many were
followed, catch-ups, reply drafts and how many were posted, digests"). The counts live in the `AiInteractions`
table, which holds the kind, the person, the provider, whether the fallback answered and the outcome, and never any text.

To use a real model, set `AI_PROVIDER=Gemini` and `AI_API_KEY` in your own `.env` (a free key comes from
https://aistudio.google.com/apikey; the key is never committed or logged) and run `docker compose up -d api`. The model
is `AI_MODEL` (default `gemini-3.5-flash-lite`; Google retires models, so change it if a call starts failing with 404).
The adapter sends the instruction and the text as separate parts, forces the answer into a fixed JSON shape, retries once
on a busy model (503), and never repeats a refused call. A free key allows only a few calls a minute, so a burst of 429
answers is normal: the fallback covers it and the API log says "The Gemini API answered 429". Any other provider can be
added as one more `IAiProvider` adapter with no change to the business logic. The Playwright tests that need an AI answer
run in CI with the rule-based provider; against a live provider they are skipped unless `AI_LIVE_TESTS=1` is set (then run
one file at a time with `--workers=1`).

## Architecture

```mermaid
flowchart LR
    Browser --> Web["web: nginx and Angular"]
    Web -->|"/api and /health"| Api["api: ASP.NET Core"]
    Api --> Db[("db: SQL Server")]
    Api -->|SMTP| Mail["smtp4dev"]
    Api -.-> Files[("uploads volume")]
```

## Tooling

Windows 11, PowerShell, .NET SDK 10.0.404 (net10.0), EF Core 10.0.16, Node 26.13.1, npm 11.20.0,
Angular CLI 22.3.0 with Tailwind CSS 4 and Angular CDK, Docker 29.9.3 and Compose v5.7.1.

## Front-end UI

The screens follow the designs in `docs/designs` (Stitch exports and the design system notes).

**Light and dark.** The switch in the top bar and on the signed-out pages changes the theme. Until somebody uses it the app follows
the device; a choice is kept in the browser (`helpdesk.theme`), wins over the device and reaches the other open tabs. The theme is
one class on `<html>`: components use colour tokens (`bg-surface`, `text-primary`) and never a fixed colour, and both sets of
values are in `src/styles.css`. `public/theme-init.js` sets the class before the first paint, so there is no white flash; it is a
file because the CSP allows no inline script. `theme.spec.ts` fails when text on a main screen is too faint in the dark (WCAG AA).

- Styling is Tailwind CSS 4. The design tokens (colours, type scale, spacing, radius, motion) are CSS variables in
  `frontend/src/styles.css`, with a light and a dark set, and are exposed to Tailwind through `@theme inline`.
  Shared look-and-feel classes (`card`, `btn-primary`, `field-control`, `table-row`) live in the same file.
- Fonts (Outfit, Source Sans 3, JetBrains Mono) are bundled from `@fontsource-variable`, so the app makes no calls to
  third-party hosts.
- Icons are a Material Symbols subset font in `frontend/public/fonts`. The icons in use are listed in
  `frontend/src/app/shared/ui/icon-names.ts`. After adding a name there, run `npm run icons` (needs internet once) and
  commit the regenerated font.
- Reusable pieces (badge, field, pagination, empty/error/skeleton states, stat card, page header, avatar, toasts) are in
  `frontend/src/app/shared/ui`.
- The sign-in page shows one-click demo accounts in development and in the Docker stack, which builds the web app with the
  `demo` configuration (`environment.demo.ts`). A plain production build has none.

## Security

- **Access.** Every endpoint is deny-by-default: 401 without a token, 404 for a request outside your visibility, 403 for a
  role that may not use the action. A unit test keeps a reviewed list of all endpoints and their access, so adding or
  loosening one fails the build until the list is changed on purpose. The Playwright permission matrix runs every action
  on a request as nobody, the owner, another Requester, the Assignee, another Assignee and an Admin.
- **Passwords and sessions.** Passwords are stored only as ASP.NET Core Identity hashes. A first password (an Admin
  creating a person) and a temporary password (an Admin setting one) are only for the first sign-in: until the person
  chooses their own with `POST /api/auth/change-password`, the API answers 403 with the code `password_change_required` on
  everything except reading who they are, choosing the password and signing out. The change asks for the current
  password, and a wrong one counts toward the lockout like a wrong sign-in (5 failures lock the account for 15 minutes). The audit log
  records that a person chose a password, never the password. Every token
  carries the account's security stamp and its own id, and both are checked against the database on every request: a new
  password (chosen by the person or set by an Admin), a deactivation and a role change end the open sessions at once, and
  `POST /api/auth/logout` ends that one token (its id is kept only until the token would have expired anyway). The seeded
  demo accounts are not asked to choose a password, so the demo and the tests can sign in as they are.
- **Locked accounts.** Every sign-in that fails gets the same 401 with the same words: a wrong password, an address without an
  account, an inactive account and a locked one, also when the password is right. The time an answer takes
  does not tell them apart either: the three that skip the password check do the same hashing work, and none is answered before 300 ms.
  The sign-in page does not mention locking. The owner is
  told by one email per lock instead: when it happened, that it ends by itself, how to reset the password (which unlocks the account at
  once) and to tell IT support if it was not them. An Admin sees who is locked on the Users screen and can unlock them. Someone who is
  already signed in and types their current password wrongly is told plainly that the account is locked.
- **Sign-in history.** Every attempt that reaches the password check leaves one line in `SignInEvents`; attempts stopped by the limit of
  sign-ins per minute do not. A line never holds a password. The browser is kept as a few known words ("Chrome on Windows"), never
  as the header the caller sent. An IP address is personal data, so a daily job deletes lines after 90 days (a fixed time, not a setting). A
  line is saved apart from the sign-in itself: a fault there is logged and keeps nobody out. People who type a password into the email
  box are refused before anything is written, unless what they typed looks like an email address.
- **Forgotten passwords.** `POST /api/auth/forgot-password` takes an email address and always answers 202, whether or not an
  active account has that address, so it cannot be used to find out who has one; only an active account is emailed. The
  email holds a link, `{Notifications__PublicBaseUrl}/reset-password#token=...`, with the token after the `#` so that it
  never reaches a server log or a Referer header. The token is 32 random bytes, only its SHA-256 is stored
  (`PasswordResetTokens`), and the link works once, for 30 minutes; a newer link replaces an older one, and asking again
  within 2 minutes sends nothing new (so an address cannot be flooded). `POST /api/auth/reset-password` takes the token
  and the new password (the usual rule). A password the rule refuses does not use the link up. Choosing a password this way
  ends every open session, clears a lockout, clears the first-password flag and leaves one `PasswordReset` line in the audit
  log (never the password or the token). Asking for a link and using one share their own limit of 5 a minute per client
  address, apart from the sign-in limit. The 30 minutes, the 2 minutes and the 5 a minute are fixed, not settings. An Admin
  can still set a temporary password for a person whose mailbox is not available.
- **API headers.** Every answer carries `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, a
  `Permissions-Policy` that switches off camera, microphone, location, payment and USB, cross-origin opener and resource
  policies, and `Cache-Control: no-store`. Answers from the API carry a Content-Security-Policy of `default-src 'none'`.
- **Web app headers and CSP.** nginx sends a Content-Security-Policy with no `unsafe-inline` and no `unsafe-eval`:
  scripts and styles come from the app's own files only. The one runtime style the Angular CDK adds is allowed with a
  per-response nonce (nginx puts its request id into the `style-src` nonce and into `index.html`, and `ngCspNonce` hands
  it to Angular). Hashed `.js`, `.css` and font files are cached for a year; `index.html` is never cached.
- **Uploads.** nginx accepts 1 MB bodies everywhere except the attachment route, where it accepts 30 MB (5 files of 5 MB);
  the API enforces the real limits.
- **Packages.** The backend build fails on a high or critical advisory (`backend/Directory.Build.props`, NuGet audit).
  Run `dotnet list package --vulnerable --include-transitive` and `npm audit` (in `frontend` and `tests/playwright`) to
  check; all report nothing at the time of writing.
- **Status.** `/health` and the status page tell anyone whether the API works, and nothing else. The build number and the environment
  are for Admins.
- **Database login.** In a real deployment the API signs in to the database with a login that can read and write rows but cannot
  change tables, cannot change or delete audit entries, and cannot change the sign-in history (it does delete old lines). Only the
  migration step has the administrator's login.
- **API docs.** The OpenAPI document and Swagger UI are served only when `Features__ApiDocs` is `true`.

## Quick start (everything in Docker)

```powershell
Copy-Item .env.example .env
# edit .env and set your own passwords
docker compose up --build -d
docker compose ps
```

| What | URL |
| --- | --- |
| Angular app (sign in) | http://localhost:8080 |
| API status page | http://localhost:8080/status |
| API and Swagger UI | http://localhost:5080/swagger |
| Health | http://localhost:5080/health |
| smtp4dev inbox | http://localhost:5100 |
| SQL Server | localhost,1433 (user sa) |

Reset everything, including the database: `docker compose down -v`.

This stack is for development, the demo and the tests. To run the HelpDesk for real users, follow
[deploy/README.md](deploy/README.md): HTTPS, Azure SQL, real email, backups, and no test tools or demo accounts.

## Local development

Run SQL Server and smtp4dev in Docker, and the API and Angular on your machine.

```powershell
docker compose up -d db smtp4dev
cd backend
dotnet run --project src/HelpDesk.Api      # http://localhost:5080
# in another window
cd frontend
npm start                                  # http://localhost:4200, proxies /api and /health to 5080
```

Local secrets live in user-secrets, never in files:
`ConnectionStrings:Default`, `Seed:AdminPassword`, `Seed:RequesterPassword`, `Seed:AssigneePassword`.

## Environment variables

| Variable | Purpose |
| --- | --- |
| `MSSQL_SA_PASSWORD` | SQL Server sa password (Compose) |
| `SEED_ADMIN_PASSWORD`, `SEED_REQUESTER_PASSWORD`, `SEED_ASSIGNEE_PASSWORD` | Passwords for the seed users |
| `BUILD_NUMBER` | Shown to Admins by `/api/system/info` and the status page |
| `AI_PROVIDER`, `AI_API_KEY`, `AI_MODEL`, `AI_ENDPOINT` | AI provider (`RuleBased` default, or `Gemini`), its key, and optionally the model and API address |
| `ConnectionStrings__Default` | Database connection (set by Compose) |
| `Database__MigrateOnStartup` | Apply migrations and seed on startup |
| `Database__MigrateOnly` | Apply migrations, seed, prepare the login in `Database__AppUser` and `Database__AppPassword`, then stop (used by a real deployment) |
| `Seed__Mode` | `Once` creates the first users only in an empty database, with the addresses in `Seed__Emails__Asha` and so on. Otherwise the demo users are restored at every start |
| `Features__DevEndpoints` | Developer-only endpoints under `/api/dev` (never enable outside dev and test) |
| `Smtp__Host`, `Smtp__Port`, `Smtp__User`, `Smtp__Password` | Mail server |
| `Notifications__PublicBaseUrl` | Where the web app is served; emails link to it (default http://localhost:8080, use http://localhost:4200 with ng serve) |
| `Ai__Provider`, `Ai__ApiKey`, `Ai__TimeoutSeconds`, `Ai__DigestTimeoutSeconds`, `Ai__AssistantTimeoutSeconds`, `Ai__AdminAssistantTimeoutSeconds`, `Ai__AdminAssistantBudgetSeconds`, `Ai__CheckRateLimitPerMinute` | AI service settings (the rule-based default needs no key) |
| `JWT_SIGNING_KEY` / `Jwt__SigningKey` | Secret that signs the login tokens (at least 32 characters, never committed) |
| `Features__ApiDocs` | Serves the OpenAPI document and Swagger UI (on in Development and in the Docker stack, off by default) |
| `Features__TestEndpoints` | Turns on `POST /api/test/reset` for the Playwright tests (never outside dev and test) |
| `Security__HttpsRedirection` | `true` redirects HTTP to HTTPS and sends HSTS (set it where TLS is terminated) |
| `Security__TrustedProxies__0` | Network of a proxy in front of the API (for example `172.30.0.0/24`). When set, `X-Forwarded-For` and `X-Forwarded-Proto` count only from there |
| `Cors__AllowedOrigins__0` | An origin that may call the API from a browser. Not needed when the web app and the API share an address, as in every set-up here |

## Seed users

Passwords come from `.env` (or user-secrets). They are never committed.

| Email | Name | Role | Reports to |
| --- | --- | --- | --- |
| admin@helpdesk.local | Asha Admin | Admin | Meera Manager |
| meera.manager@helpdesk.local | Meera Manager | Requester | Asha Admin |
| ravi.requester@helpdesk.local | Ravi Requester | Requester | Meera Manager |
| priya.requester@helpdesk.local | Priya Requester | Requester | Meera Manager |
| sam.assignee@helpdesk.local | Sam Assignee | Assignee | Asha Admin |
| neha.assignee@helpdesk.local | Neha Assignee | Assignee | Asha Admin |
| omar.assignee@helpdesk.local | Omar Assignee | Assignee | Asha Admin |

Asha and Meera report to each other because every seed user must have a manager.

### Test-only users

Created by `POST /api/test/reset` (only when `Features__TestEndpoints` is on), with the Requester or Assignee password:

| Email | Role | Purpose |
| --- | --- | --- |
| tara.nomanager@helpdesk.local | Requester, no manager | Approval fallback to an Admin |
| lock.user@helpdesk.local | Requester | Lockout tests |
| lena.unavailable@helpdesk.local | Assignee, not available | Assignment skips unavailable Assignees |

## Tests and coverage

```powershell
cd backend
dotnet test HelpDesk.sln --collect:"XPlat Code Coverage" --results-directory ./TestResults
cd ../frontend
npx ng test --no-watch
```

Playwright API and UI tests need the Docker stack running (`docker compose up --build -d`):

```powershell
cd tests/playwright
npm ci
npx playwright install chromium
npm test
npm run report
```

CI runs build, lint and tests on every pull request and uploads the backend coverage report as an artifact.
The 80% service-layer coverage target is tracked, not enforced.

## Conventions

- Branches: `feature/...`, `chore/...`, `ci/...`, `docs/...`. `main` is protected; changes go through a pull request with green CI.
- Commits: Conventional Commits (`feat(api): ...`).
- Run `dotnet format HelpDesk.sln` in `backend/` before committing backend code.
- Dates are UTC `DateTimeOffset`. Code reads time through `TimeProvider`, never `DateTime.UtcNow`.
- Errors use one format: problem details plus `traceId`, and `errors` (field to messages) on validation failures.
- `data-testid` on every interactive or asserted element, kebab-case, `<page>-<element>-<type>`:
  `login-email-input`, `login-submit-btn`, `request-status-badge`.

## Known issues

- Files are not scanned for malware. Uploads are limited by type (checked from the contents), size and count, stored outside
  the web root under a random name and only sent back through the API, but a real deployment should add a scanner
  (for example ClamAV) before an attachment is made available.
- The Docker stack in the root folder is a demo set-up: plain HTTP, `/api/dev`, `/api/test`, Swagger and one-click demo accounts.
  Never put it on the internet. `deploy/` has the set-up for real users.
- Emails wait in memory until they are sent, so a restart at that moment can lose one.
- The AI privacy rule rests on pattern-based redaction. It catches emails, web and IP addresses, phone numbers, long
  numbers, asset tags and the names in the user directory, but not a name that is not in the directory or a secret written in
  plain words. The chat tells people what is hidden; it cannot make them careful.
- Sessions are JWTs kept in the browser's session storage. The strict Content-Security-Policy is what keeps a script from
  reading them; an httpOnly cookie would remove that risk but needs CSRF protection and credentialed CORS between the web
  app and the API, so it is left out. A locked account does not end sessions that are already open.

## Documentation

Spec, schema and build plan are in `docs/`.