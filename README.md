# SchoolLibrary

A web application for sharing learning resources between teachers, students and parents: links to lessons, videos and interactive pages, or files (PDF, EPUB, Markdown) uploaded to the platform. Resources are filed under subjects and grades (5th to 12th), carry a license, and can be shown right inside the page — embedded when the source allows it, or previewed in the browser when the file is uploaded.

Live version: https://pmglibrary.duckdns.org/

Interactive presentation (in Bulgarian, built with reveal.js): https://pmglibrary.duckdns.org/presentation/index.html — also linked from the "About" page.

Test accounts for the administrator, teacher and student roles are provided to the reviewers with the submission. Resources and practice quizzes can also be browsed without an account.

Built with ASP.NET Core MVC (.NET 10), Entity Framework Core, PostgreSQL and ASP.NET Core Identity. The user interface is in Bulgarian; code, comments and documentation are in English.

## Contents

- [Concept](#concept)
- [Features](#features)
- [Screenshots](#screenshots)
- [Roles and permissions](#roles-and-permissions)
- [Architecture](#architecture)
- [Data model](#data-model)
- [Services](#services)
- [Validation and security](#validation-and-security)
- [Seeding](#seeding)
- [Tests and coverage](#tests-and-coverage)
- [Getting started](#getting-started)
- [Deployment](#deployment)
- [Bulgarian voice for reading aloud](#bulgarian-voice-for-reading-aloud)
- [Writing documents locally](#writing-documents-locally)
- [Why PostgreSQL](#why-postgresql)

## Concept

Teachers keep good learning material scattered across bookmarks, chats and drives. SchoolLibrary puts it in one catalog:

- **Lessons** are materials a teacher adds and owns. A lesson can lead the students through steps: other resources, uploaded files, practice quizzes and class exams.
- **External resources** are freely licensed materials from the web (Wikisource, PhET, project Gutenberg, public videos), usually imported in bulk by an administrator from a CSV file.
- **Uploaded materials** are files a teacher uploads to the platform (PDF, EPUB or Markdown), previewed in the browser.

Every resource has an author, a license (required) and any number of subjects and grades. Students and parents can browse, keep favorites, comment and report content. Administrators moderate.

Teachers also build **quizzes** from their own **question bank**: open practice tests students can take any time, and timed exams for a class that students enter with a code, without an account. Besides the usual question types, a question can ask for a program that is run against test cases on a sandbox server. Questions can be imported from and exported to Moodle, so a teacher can move them between the two.

A teacher can also gather material into a **course**: topics in order, each holding lessons, uploads, external resources, practice quizzes, exams and assignments, taken from the catalog or made in the course itself. A course is private (members only), open (signed-in users see it and may join) or public (anyone, also without an account, reads it and solves its practice quizzes). Students join when the teacher adds them or by entering the course code. They hand in their work on an assignment as text, a PDF or photos, and the teacher grades it or returns it for correction.

## Features

- **Resource catalog** with search by title, filters (kind, subject, grade, owner, date), sorting and pagination. Every card has a picture: one the teacher has chosen (picked, pasted or dropped, made smaller in the browser), the cover of the file (for a Markdown document a miniature of its beginning with the formulas, diagrams and graphs, drawn in the browser when it is saved), the one found on the site of the resource, or a drawing for its kind. The page behind a link can also be photographed in the browser (Screen Capture API): it is shown in a frame, the picture is cut out of the shared tab, and nothing runs on the server. A teacher does it for their resource, an administrator for all links without a picture, reviewing them before they are saved; the author and license of someone else's page stay next to the picture. YouTube and Project Gutenberg are left out of it because of their terms. For new links to Wikipedia and PhET a background job takes the main picture by itself: from Wikipedia only files of Wikimedia Commons in the public domain or under CC BY / CC BY-SA, from PhET the screenshot (CC BY-NC 4.0). Such a picture is kept only with its author and license, which are shown next to it. With a YouTube API key a second job takes the picture of every YouTube video through the YouTube Data API: it is shown unchanged with the channel, the YouTube icon and a link, served from this site, and refreshed after 22 days or deleted before the 30 days the terms allow; the same check lists videos that were deleted or made private on the admin dashboard. Without a key videos keep the drawing. Without a search it opens on tiles of the subjects (each with an icon, a color and the number of resources it holds) and the newest resources; results are cards or a list, and the choice is kept in `localStorage`. The counts are grouped in the database and respect every other filter and the viewer's rights.
- **Visibility**: the owner decides who sees a resource — guests, students, parents and teachers in any combination (quick choices: everyone, signed-in users only, teachers only, only me). The owner and administrators always see it; for anyone else a hidden resource is left out of the catalog and treated as missing (404) in the details, the file download, favorites, comments and reports. The rule is one SQL-translatable expression, so lists and counts are filtered in the database.
- **Embedding**: YouTube (privacy-enhanced domain), Google Drive/Docs/Slides/Sheets, `.pdf`, `.html`, GitHub Pages and a short list of trusted domains (Wikisource, Wikibooks, Wikipedia, Gutenberg, Blockly Games, JSPaint). Everything else is shown as a link. Only `http` and `https` addresses are ever linked or embedded.
- **Uploaded files** (PDF, EPUB, Markdown, up to 50 MB), added from the same "add resource" form as links. The file type is verified from the content, not from the name. Files are stored outside the database behind a storage abstraction; the same file cannot be uploaded twice (checked by hash). Title and author are filled in from the book's metadata, and the catalog card shows a cover (other resources get a drawing for their kind, made on the server as SVG in the tones of the subject): the one inside an EPUB, or the first page of a PDF drawn in the browser with pdf.js (the server accepts only a PNG, JPEG or WebP of at most 300 KB, recognized from its bytes). The owner can replace the file later; comments, favorites and reading positions stay. Markdown is rendered to sanitized HTML (Markdig + HtmlSanitizer); formulas written as `$…$` or `$$…$$` (LaTeX, chemistry with `\ce{…}`) are drawn in the browser with KaTeX, and ```` ```mermaid ```` blocks (flowcharts, sequence, pie and bar charts, timelines) with Mermaid. A ```` ```graph ```` block plots functions written the school way (`y = 2x^2 - 3`, `g(x) = |x - 2|`, `y = sin(x)`, with `x: -2pi..2pi`, vertical lines and labelled points); it is drawn on the server as SVG, without JavaScript. A ```` ```geometry ```` block draws a geometric figure the same way: named points (`A = (0; 0)`), triangles and polygons, segments with a label, lines, rays, circles (by radius or through a point) and angle marks (a square for a right angle), with one scale on both axes and, if asked, a grid with axes. Code blocks in a known language (```` ```csharp ````, `python`, `java`, `js`, `cpp`, `sql`, `html`, `css`, `json`, `php`, …) are colored on the server with ColorCode, with the language named in the corner; the colored text is checked to hold nothing but spans, and the colors follow the theme.
- **Documents written in the site** ("New document", teachers): a Markdown editor (CodeMirror) with a live preview next to it, rendered by the server with the same renderer and sanitizer as the document page, then formulas, diagrams and graphs drawn as on that page. A toolbar formats the text (headings, bold, lists, links, tables, inline code, and code blocks in a language picked from a menu: C#, Python, Java, JavaScript, C++, SQL, HTML, CSS or none; picking a language for a selected block changes it) and opens helpers: a formula dialog with buttons that show the formula they insert and a live preview, diagram templates (flowchart, pie, bar and line charts, timeline, mind map, sequence), geometry templates (triangle with a height, inscribed triangle, parallelogram, a line in a coordinate grid) and a graph dialog (functions, range, points) previewed by the server; a selected formula or graph opens for editing. Pictures are added with a button, Ctrl+V or by dropping a file into the text: PNG, JPEG, GIF or WebP recognized from the bytes, up to 2 MB, at most 100 a day per teacher, served from the site by the random id of the stored file. A short cheat sheet sits under the editor; the text is kept as a draft in the browser until it is saved. The document is saved as an uploaded `.md` file named after its title, so it gets the same license, visibility, favorites and comments as any upload. "Edit text" opens a saved Markdown document (also an uploaded one) in the same editor; the new text becomes a new version of the file, an unchanged text changes nothing, and an unsaved draft of that document is offered rather than loaded, since it may be older than the saved text.
- **Readers** in the page, on phones as well:
  - *PDF* (pdf.js): fit to width or page, zoom, page navigation, selectable text, dark pages, full screen.
  - *EPUB* (epub.js): font, line spacing, justified text, hyphenation, two pages; bookmarks, full-text search, highlights in four colors with notes (downloadable as Markdown).
  - *Markdown*: a contents menu from the headings, "whole document" or "by chapter" (chapters start at the highest heading level used at least twice), and the place where the reader stopped, saved like the other readers (on the server when signed in, in the browser for a visitor) and offered with a "continue from …" button instead of a jump; bookmarks (kept like the EPUB ones) and full-text search with highlighted matches that leaves formulas, diagrams and graphs out; highlights in four colors with notes (downloadable as Markdown), kept as a quote (the passage and a little text around it), so they are found again after the teacher edits the document; a highlight whose text was removed stays in the list of notes; read aloud, where a simple formula is spoken in words ("x^2 + 1" → "x squared plus 1"), any other formula, a diagram, a graph or a block of code is named in a word, and "by chapter" opens the next chapter when the reading gets there.
  - Both remember the last page — in the account for signed-in users (on any device), in `localStorage` for guests.
  - *Read aloud* in all three readers with the browser's own voices (Web Speech API): the current sentence is highlighted and the page follows it, with a choice of voice and speed. The text never leaves the browser. See [Bulgarian voice for reading aloud](#bulgarian-voice-for-reading-aloud) for adding a Bulgarian voice.
- **Find resources** (teachers): a topic is searched in a fixed list of sources (Wikipedia, Wikisource, Wikibooks, PhET, Project Gutenberg, Internet Archive, GeoGebra, Scratch and, when an API key is set, YouTube). Each suggestion shows its source, license, whether it can be embedded and whether the catalog already has it; nothing is saved until the teacher ticks it. Users never give an address to fetch, so the server cannot be made to call arbitrary hosts. YouTube results are embeddable videos only, with strict safe search; Creative Commons videos get CC BY 3.0, the rest the standard YouTube license.
- **Licenses**: required for every resource, managed by administrators, shown in the list and the details.
- **Duplicate protection**: links are normalized and must be unique in the catalog and, separately, in every course (the same goes for uploaded files).
- **Favorites** with a personal paged list.
- **Comments** under a resource (up to 500 characters, newest first, paged).
- **Online libraries**: a page of cards linking to external digital libraries, managed by administrators. Each site's icon is downloaded once by the server and served from the platform, so visitors' browsers never contact the other site.
- **Lesson path**: a teacher adds to a lesson any resource or uploaded file they can see, and their own practice quizzes and class exams, picked from four tabs with search and a "same subject" filter (at most 30 steps, each with an optional short note). The steps are shown as a row of numbered stops at the top of the lesson and of every page it leads to, with "Back" and "Next" above and under the content, so students go through the lesson in order without hunting for links. A page opened with `?lesson=` shows the path only when it really is a step of a lesson the viewer may see. The stops already opened get a tick, kept only in the browser. An exam step leads students to the code entry page and never shows the code (the teacher gives it in class); teachers land on the exam's results and monitoring. Steps hidden from students are left out of their path (the teacher sees them marked), and a closed exam is shown faded.
- **Courses** (created by teachers): topics in an order the teacher sets, each holding lessons, uploaded files, external resources, practice quizzes, exams and assignments; any topic or item can be hidden from students, shown from a chosen date and time, or given only to some groups of students. Every course starts with an announcements topic, always first, where its teachers post messages in Markdown. Content is picked from the catalog (anything the teacher can see, own quizzes and exams) or created right in a topic ("Create in the course": a lesson, a document, an upload, a link, a practice quiz, an exam or an assignment); a course's own content is not listed in the catalog, the practice list or the newest resources, and whoever may read the course sees it while it sits in a visible item. Three access levels: *private* (members only), *open* (listed for signed-in users, who may join on their own) and *public* (anyone reads the content and solves the practice quizzes, also without an account, which helps classes of young students who find registering hard). Members are added from a search by name or e-mail (at least 2 characters, never the whole user list) or join with an 8-character course code, optionally waiting for the teacher's approval; the owner can invite other teachers, who then manage the content and the students. Classmates do not see who else is in the course. A course exam needs no code: a member starts it from the topic, the attempt carries the name from the profile, and it can be continued from any device. Practice runs are kept in the member's profile, and the course page shows each practice's progress ("started", last and best score; a public course's guest sees "started in this browser" from the browser's own storage). A page opened from a course shows a course bar — the course, the topic and its items — with "Back" and "Next" through the whole course, only when the item really is in the course as the viewer sees it. The course list has the same navigation as the catalog: scopes (mine, open, all for administrators, archive), search, grade chips, subject tiles, cards or a list. The teacher can preview the course as a student, also as one of a chosen group. A teacher can copy a course for the next year or another class: a page first lists what the new course will have and what stays behind (students, answers, announcements), and can archive the old course. Another teacher may copy a public course whose license allows it, and gets only what everybody sees, without exams and assignments; the copy names the course it is based on. A finished course can be archived; deleting a course removes its own content and files, and a course whose exams have attempts or whose assignments have handed-in work can only be archived. Administrators see every course and can hide, delete or transfer one to another teacher, but do not edit its content.
- **Course pages**: the course shows its topics as cards, and each topic has a page of its own with a card for every item, illustrated by the cover of the file or by a drawing for its kind (made on the server, nothing is loaded from other sites). The contents of the course stay beside its pages, or behind a button on a phone, and a bar leads through all items in order. Teachers edit on separate pages, so the course looks to them as it does to the students.
- **Progress through a course**: a student sees the percent done, a link to where to go on and the nearest deadline. A material is marked as read when it is opened (the mark can be taken off); a practice, an exam or an assignment is done once handed in. Only the student sees this. A topic with an opening date can be shown locked: students see its name and the date, and nothing of what is inside.
- **Groups in a course**: the teacher divides the students into groups (up to 20, a student is in at most one) and picks the groups a topic or an item is for. For everyone else the content does not exist, by a direct address as well. The teacher is warned when a topic and its item have no group in common, and a group cannot be deleted while something is only for it.
- **Gradebook and progress**: a table of the course's students by its exams and assignments shows the points, the grade by each column's own method, and what is not started, being solved, waiting for review, returned, missing or late, with an average per student and per column. It is filtered by kind and by group, a cell opens the student's work, and the table downloads as a CSV file that Excel opens with Bulgarian settings. Work that is not for the student's group is shown as "—" and never counts as missing; practice quizzes are left out, because a teacher does not see a student's runs. The student has a page of their own with their results (exam results once they are released), practice progress and what is still to be done, the nearest deadline first.
- **Assignments** (in a course, for its members only): the teacher writes the task in Markdown, attaches up to 3 PDF files and sets what is handed in (text, files or both), the points, an optional deadline, whether late work is accepted, and optionally a grade by the same scales and formulas as the exams.
  - The student writes in the Markdown editor with a live preview and adds one PDF and up to 5 photos (10 MB each). The draft is saved on the server a moment after each change, so it can be continued on another device; photos are made smaller in the browser, which also drops the location a phone stores in them. The page works without JavaScript too.
  - Handed-in work can be replaced until the deadline while the teacher has not reviewed it; late work is marked with how late it was.
  - The teacher sees who has handed in, reads the text, photos and PDF on one page, gives points with a comment or returns the work for correction, and goes on to the next work that waits. The student sees the result at once; returned work stays with its comment and the correction is a new try. If the student replaced the work while the teacher was reading it, nothing is saved and the new work is shown.
  - The course page shows the student's state ("started", "handed in", "returned", the points) and the teacher how many works wait for review.
- **Question bank**: teachers keep questions in a tree of sections (topics and subtopics), move questions between sections and reuse them in any number of quizzes. The bank is browsed by section or by question, with filters by subject, grade, topic and type and a search in the question text, and the questions found can be moved or deleted several at a time; sections still without a subject have a filter of their own.
- **Eight question types**:

  | Type | The student | Grading |
  |---|---|---|
  | Single choice | picks one option | the correct option earns all points |
  | True/false | picks "True" or "False" | as single choice |
  | Multiple choice | ticks any options | each option has a share; the sum of the ticked shares, cut to 0–100% (ticking everything earns nothing) |
  | Short answer | types a word or phrase | the best matching accepted answer (`*` is a wildcard, optional case sensitivity, Latin look-alike letters are read as Cyrillic) |
  | Numerical | types a number (`,` or `.`) | correct within a tolerance (±) |
  | Matching | picks an answer for each item | the share of correct pairs; extra answers can be added as distractors |
  | Description | — | text between the questions (instructions, a passage to read); no points, no number |
  | Code | writes a program in C#, Java, C++ or Python, picking the language while solving | the program runs on a sandbox server with the input of each test case; a test passes when the output matches; all or nothing, or the share of the passed tests by weight |

  Every question has its own points (1–100), and its text (up to 4000 characters) can hold pictures (PNG, JPEG, GIF or WebP up to 2 MB, placed with a `[[img:N]]` marker). The score is the sum of the earned points, partial credit included.
- **Questions written in Markdown**: a "Formatting" switch in the question forms turns the question text (and the task of a code question) into the same Markdown editor and toolbar as documents, with a live preview from the server: bold text, lists, tables, formulas, code blocks, diagrams, graphs and geometric drawings. The question is shown rendered when it is solved, in the results and in the bank, and as one line of plain text where only text fits (drop-downs, lists). The format is stored with each question, so older questions stay plain text.
- **Code questions**: the student writes in a code editor (CodeMirror: line numbers, highlighting, auto-indent, hints) and may press "Check" before submitting; the teacher can take a percentage of the points for every failed check. Example tests are shown, hidden tests report only passed or failed, and "Show differences" marks where the output differs from the expected one. The application never runs code itself: programs go to a separate [Jobe](https://github.com/trampgeek/jobe) sandbox server. Practice is checked at once; exam programs are checked by a background worker, so a submission does not wait for the sandbox. Questions are imported from and exported to Moodle's CodeRunner format.
- **Quizzes**: a quiz is put together from pinned bank questions and "draw N random questions from a section" items, with optional shuffling of questions and options. Questions are picked on a page that filters the bank by subject, grade, topic and type, searches their text and adds several at once; the quiz shows where every question comes from and how many each topic gives. A quiz shows all questions on one page or one question per screen with a navigator. *Practice* quizzes are open to everyone, with instant feedback and unlimited retries, and can be a step of a lesson. A signed-in student's run is kept in the profile, so it goes on from the same place on any device; "start over" archives it (the last 20 runs of each quiz stay in "My practice"), and "only the hard ones" draws the questions the student missed last time. A visitor's answers stay in the browser for 7 days.
- **Class exams**: a teacher keeps a list of classes and assigns a practice quiz to a class as an exam with its own code, time limit and proctoring limit. Students enter the code, then their name and class number (no account needed); each class number gets one attempt. The time limit is checked on the server as well, and a late submission is accepted but marked with how late it was. The teacher opens and closes the exam and decides when the results are released; after that a student sees the points, the grade and the answers. Light proctoring: a fullscreen button, counting how many times the student leaves the tab or window, and auto-submit once the limit is passed. Teachers review the attempts (score, grade, time, leave count) with pagination. Answers are saved on the server as the student goes, so a closed browser loses nothing: the teacher watches the class live (answered questions, time left, leaves, who is online), can submit an attempt or all unfinished ones, and attempts whose time has run out are submitted by a background worker. An analysis page shows the results per topic (the bank section of each question) and per question, the most common wrong answers and a student × topic table, with weak topics (below 50%) marked.
- **Grading**: the grade uses the Bulgarian 2–6 scale. An exam is graded by one of three methods: a teacher's own *grade scale* (percent thresholds for 3, 4, 5 and 6; the default is 30/50/70/85), *points ÷ maximum × 6*, or *2 + 4 × points ÷ maximum*. With a formula the grade has two decimals and anything below 3.00 is 2. An exam points to its scale, so editing the scale regrades its exams. The teacher can override the points of any answer and leave a comment the student sees, also after the results are released; "restore automatic points" undoes it.
- **Question import and export**: questions are imported into a section from Aiken text or Moodle XML (every type above, with points and answer shares; unsupported types are skipped with a reason). A section (with its subsections as Moodle categories) or a quiz can be downloaded as Moodle XML and imported into Moodle or back into the platform. A Markdown question is written as HTML, since Moodle's own Markdown format would break the formulas: formulas stay as `\( … \)` for Moodle's MathJax filter, graphs and drawings become SVG files in the question (Moodle removes inline SVG), and diagrams stay as their source text. The Markdown goes with it in a comment, together with a hash of the HTML, so importing the file back into the platform restores the Markdown; a question edited in Moodle since comes back as plain text. Questions written in Moodle's Markdown format are imported as Markdown.
- **Reports** for a resource or a comment (copyright, inappropriate content, broken link, other) with moderation in the Admin area.
- **Admin area**: dashboard, subjects, grades overview, licenses, users and roles, teacher approvals, finding the missing card pictures of older links to Wikipedia and PhET, photographing the pages of links without a picture, deleting accounts (not one's own, not the last administrator), reports, and CSV import of resources (preview with new/duplicate/invalid rows, then confirm).
- **Accounts**: registration as student, parent or teacher; account deletion (resources stay in the catalog; comments, favorites and handed-in work with its files are removed).
- **Custom error pages** for 400, 403, 404 and 500.
- **Themes and layout**: responsive Bootstrap 5.3, compact side menu, four color themes saved in `localStorage`.

## Screenshots

The interface is in Bulgarian. The catalog is shown in the light theme, the other pages in the "Sahara" theme.

### Catalog

Home page with the newest resources:

![Home page with the newest resources as cards](docs/screenshots/01-home.png)

Subject tiles with resource counts, the kind switch and the grade filter:

![Catalog with subject tiles](docs/screenshots/02-catalog-tiles.png)

Results for one subject, as cards and as a list:

![Catalog results as cards](docs/screenshots/03-catalog-results.png)

![Catalog results as a list](docs/screenshots/04-catalog-list.png)

Dark theme and the theme menu:

![Catalog in the dark theme](docs/screenshots/05-theme-dark.png)

An embedded GeoGebra material:

![Resource details with an embedded GeoGebra material](docs/screenshots/06-resource-embedded.png)

### Readers

PDF reader (pdf.js) with page navigation, zoom, dark pages and read aloud:

![PDF reader](docs/screenshots/08-pdf-reader.png)

EPUB reader with text settings and a highlight:

![EPUB reader with the text settings open](docs/screenshots/09-epub-reader.png)

Read aloud: the sentence being read is highlighted; voice and speed are chosen per language:

![Read aloud in an English book with the speed list open](docs/screenshots/10-read-aloud.png)

### Teacher

Adding a resource: kind (lesson, external resource or uploaded file), license, visibility, subjects and grades:

![Add resource form](docs/screenshots/11-add-resource.png)

"Find resources" in a fixed list of sources, with license, embeddability and duplicate check:

![Find resources](docs/screenshots/12-find-resources.png)

The question bank with sections and the eight question types:

![Question bank section](docs/screenshots/13-question-bank.png)

Editing a code question:

![Code question editor](docs/screenshots/14-question-editor-code.png)

A quiz built from random draws from bank sections:

![Quiz details](docs/screenshots/15-quiz-details.png)

### Student

Practice feedback after submitting:

![Practice quiz with feedback per question](docs/screenshots/16-practice-feedback.png)

A code question: editor with hints, "Check" and "Show differences":

![Code question with check results and differences](docs/screenshots/17-code-question.png)

A class exam with one question per screen, the timer and proctoring, and a forced submission after leaving the page too often:

![Class exam with timer and question navigator](docs/screenshots/18-exam-taking.png)

![Exam submitted by the proctoring limit](docs/screenshots/18-exam-taking_2.png)

### Exams and grading

Exam settings: time limit, proctoring, one question per screen, grading method and code hints:

![Exam settings](docs/screenshots/19-exam-details.png)

Reviewing an attempt: test results per program, penalties for failed checks, and the teacher's points and comment:

![Attempt review with manual points](docs/screenshots/20-attempt-review.png)

A teacher's grade scales:

![Grade scales](docs/screenshots/21-grade-scales.png)

### Administration

Dashboard:

![Admin dashboard](docs/screenshots/22-admin-dashboard.png)

Users and roles, with a teacher waiting for approval:

![Users and roles](docs/screenshots/23-admin-users.png)

CSV import preview:

![CSV import preview](docs/screenshots/24-admin-import.png)

Reports:

![Reports moderation](docs/screenshots/25-admin-reports.png)

Choosing a subject's icon and color:

![Subject icon and color picker](docs/screenshots/26-admin-subject-picker.png)

### Other

Custom error page:

![Custom 404 page](docs/screenshots/27-error-404.png)

On a phone:

<p>
  <img src="docs/screenshots/28-mobile.png" alt="EPUB reader on a phone" width="45%">
  <img src="docs/screenshots/28-mobile2.png" alt="Home page on a phone in landscape" width="50%">
</p>

## Roles and permissions

Every registered user has the base role `User` plus one more role.

| Role | Can do |
|---|---|
| `Student`, `Parent` | Browse, favorites, comments, reports; learn in the courses they are members of, and in open and public ones; hand in assignments as a member |
| `Teacher` | Everything above, plus create, edit and delete **own** resources; find resources; the steps of own lessons; own question bank, quizzes, classes, exams and grade scales; review and correct the attempts of own exams; create courses and manage their topics, content, members and groups, and read their gradebook (also as a teacher invited to someone else's course); set assignments and review the handed-in work |
| `Administrator` | Manage subjects, licenses, online libraries, users, reports and imports; delete any resource (but not edit someone else's); see and manage every teacher's quizzes and question bank; see every course and its gradebook, hide, delete or transfer it (but not edit its content); read the handed-in work (but not grade it) |

Registration lets a user choose student, parent or teacher. Students and parents get the role at once. A teacher request waits for an administrator's approval and until then works as a student. The first registered user becomes the administrator.

Practice quizzes are open to any visitor; class exams are solved anonymously by code, so a student needs no account to sit one. Course exams are the opposite: no code, but only signed-in members of the course take them, and the same goes for assignments. Every course decision (who sees the course, its content and hidden items, who edits what) goes through one class, `CourseRights`, with an SQL-translatable version for the lists. When a topic or an item is shown to students (hidden, not yet time, not for their group) is decided in one more, `CourseVisibility`.

## Architecture

The solution has four projects and a tool (`SchoolLibrary.slnx`):

| Project | Contents |
|---|---|
| `SchoolLibrary.Data` | Entities, enums, `ApplicationDbContext`, EF Core migrations, seeders |
| `SchoolLibrary.Services` | Service interfaces and implementations, `ServiceResult`, `PagedResult`, CSV import, DI registration (`AddApplicationServices`) |
| `SchoolLibrary.Web` | MVC controllers, `Areas/Admin`, Identity UI, Razor views, view models, middleware, static files |
| `SchoolLibrary.Tests` | xUnit tests with Moq and EF Core InMemory |
| `tools/SchoolLibrary.MdPreview` | `sl-md-preview`: a local live preview of Markdown documents with the site's renderer (see [Writing documents locally](#writing-documents-locally)) |

Dependencies point one way: `Web` → `Services` → `Data`. Controllers stay thin: they handle HTTP, validate input and redirect. All business rules live in services, which return a `ServiceResult` (success, or an error kind such as `NotFound`, `Conflict`, `Invalid`, `Forbidden` with a Bulgarian message).

Forms are bound to view models, not to entities, so a request cannot set fields the form does not have.

## Data model

| Entity | Notes |
|---|---|
| `ApplicationUser` | Identity user with first and last name, `CreatedOn`, teacher request flag |
| `Resource` | Title, description, URL (+ normalized URL, unique in the catalog and in each course), kind (lesson, external or upload), author, source, owner (nullable), license, audience (flags for guests, students, parents and teachers; check constraint 0–15), course (nullable: a course's own material, restricted delete), chosen picture (unique storage key and type — PNG, JPEG or WebP — checked by constraints) and, for one found on another site, its author, license and source (a constraint keeps them together), time of the next lookup |
| `ResourceFile` | An uploaded file's metadata: storage key (unique), original name, content type, size, SHA-256, cover key (unique) and cover type; one per resource. The bytes live in the file storage, not in the database |
| `ResourceVideo` | What YouTube said about the video of a resource: title, channel, when it was asked and since when the video does not work; one per resource, kept for less than 30 days without a refresh |
| `ReadingPosition` | Where a user stopped in a book or PDF (location, percent 0–100); unique per user and resource, the last five kept |
| `Bookmark` | A place in an EPUB book with a label; unique per user, resource and location |
| `Highlight` | A marked passage in an EPUB book: location, a copy of the text, color (four allowed, check constraint), optional note |
| `Category` | A subject with an icon and a color from a closed list (check constraints). Many-to-many with `Resource` |
| `GradeLevel` | A grade, 5 to 12. Many-to-many with `Resource` |
| `License` | Name (unique), description, text URL. `AllowsCopying` lets another teacher copy a public course or an uploaded file under it. Restricted delete while resources or courses use it |
| `Favorite` | Composite key (user, resource) |
| `Comment` | Text up to 500 characters, author, resource |
| `Report` | Reported resource or comment, reason, description, status, a copy of the reported text |
| `OnlineLibrary` | An external library card: name, description, URL, icon, sort order, and the key of its downloaded site icon |
| `Section` | A topic in a teacher's question bank; sections form a tree (parent section, nullable) |
| `Question` | Text, type (one of the eight), points, case sensitivity for short answers, display order; for code: language, task statement, starting code, all-or-nothing flag, penalty per failed check; belongs to a bank section (or, for older quizzes, directly to a quiz) |
| `AnswerOption` | Option text, share of the points in percent (−100 to 100), tolerance (numerical), matching answer (matching), display order |
| `QuestionImage` | A picture in a question's text: number (1–10, unique in the question), storage key, type (PNG, JPEG, GIF, WebP) and size (≤ 2 MB) checked by constraints, description |
| `DocumentImage` | A picture in a document written in the editor: unique storage key, type (PNG, JPEG, GIF, WebP) and size (≤ 2 MB) checked by constraints, owner (kept as NULL when the profile is deleted), upload time |
| `CodeTestCase` | A test of a code question: input, expected output, example and hidden flags, weight, order |
| `Quiz` | Title, description, mode, shuffle settings, one question per screen, published flag, owner (nullable), course (nullable: a course's own practice) |
| `LessonItem` | A step of a lesson: order, note (≤ 200) and exactly one target — a resource, a quiz or a class exam (check constraint); a target appears once per lesson (unique indexes), a lesson cannot be its own step; removed with the lesson or the target |
| `Course` | Title, description (Markdown), access (private, open, public; check constraint), course code (unique, nullable = off), approval flag, license (required unless private, check constraint), archive date, hidden-by-administrator flag, owner (kept as NULL when the profile is deleted), the course it was copied from (link, title and author; the title stays after the original is deleted); many-to-many with subjects and grades |
| `CourseMember` | A user in a course: role (teacher or student), status (active or waiting for approval; only a student may wait, check constraint), join date, group (students only, check constraint); unique per course and user, removed with either |
| `CourseGroup` | A part of a course's students: name (unique in the course). A topic or an item linked to groups is shown only to their students, one without groups to everybody; a group in use cannot be deleted, because its content would become visible to all |
| `CourseTopic` | A topic of a course: order (≥ 1), title, summary, hidden flag, time from which it is shown (nullable), flag to show it locked until then, announcements flag (one per course); many-to-many with groups |
| `CourseAnnouncement` | A message of a course's teacher: Markdown text (≤ 4000), author, created and edited time |
| `CourseItem` | An item of a topic: order, note (≤ 200), hidden flag, time from which it is shown (nullable) and exactly one target — a resource, a quiz, an exam or an assignment (check constraint); a target appears once per topic (unique indexes), so the same resource can come back in a review topic; many-to-many with groups |
| `CourseItemVisit` | A student and a course item they opened: last opening, done mark; one per student and item, removed with either and never shown to teachers |
| `PracticeSession` | A signed-in student's run of a practice quiz: kind (whole quiz or only the hard questions), seed of the option order, the answers so far (JSON), start, submit and archive times, score; one active run per user and quiz (filtered unique index) |
| `PracticeAnswer` | The questions of a run in their order, with the points earned, the correct flag, failed checks and code results |
| `QuizItem` | One line of a quiz: a pinned bank question, or "draw N random questions from a section" |
| `Assignment` | A task in a course: title, text (Markdown, ≤ 20 000), deadline (nullable), late work allowed, accepts text and/or files (at least one), points (1–100), grading method and scale (optional), open flag |
| `AssignmentFile` | A PDF attached to an assignment by the teacher: storage key (unique), name, type, size |
| `AssignmentSubmission` | One try of a student: number (unique per assignment and student), status (draft, handed in, returned, graded; a concurrency token), text, times, seconds late, points (only when graded), comment, reviewer (kept as NULL when the profile is deleted); at most one draft per student (filtered unique index); removed with the student's profile, restricted delete from the assignment |
| `SubmissionFile` | A PDF or a photo in a try: storage key (unique), order, name, type, size |
| `SchoolClass` | A teacher's class (a name, unique per teacher) |
| `GradeScale` | A teacher's grade scale: name (unique per teacher), thresholds for 3, 4, 5 and 6 in percent (check constraints: 0–100 and rising) |
| `ExamAssignment` | A quiz assigned to a class or to a course (exactly one, check constraint; a course exam has no code) as an exam: code (unique), time limit, proctoring limit, one question per screen, code hints, grading method and scale (restricted delete while used), open flag, results released flag |
| `QuizAttempt` | One run of a quiz: unguessable token (unique), student name and class number (unique per class exam), user (course exams; unique per exam, removed with the profile), a draft of the answers (JSON), who submitted it (student, teacher or the time limit), start and submit times, seconds late, score and maximum (decimal, for partial credit), leave count and flag |
| `AttemptQuestion` | The questions served to an attempt, in their order (a snapshot taken at the start, so random draws stay fixed) |
| `AttemptAnswer` | A student's answer to one question: the picked option, the typed text or the program, the automatic points, the teacher's points and comment, whether it was correct; for code, the results per test (JSON) and a "waiting for the check" flag |
| `AttemptAnswerChoice` | The ticked options of a multiple-choice answer and the chosen pairs of a matching answer |
| `CodeCheck` | One "Check" of a program during an exam, counted for the penalty and the limit of 30 checks per question |

## Services

| Service | Responsibility |
|---|---|
| `IResourceService` | Search, filter, sort, paging, catalog counts per kind and subject; visibility; create, update, delete with ownership rules; duplicate check |
| `IResourceUploadService` | Validate an uploaded file (type by content, size, hash duplicate), store it and create the resource and its `ResourceFile` in one transaction; replace the file of an uploaded resource; save a document written in the editor as an `.md` file (`CreateDocumentAsync`), open and save its text again (`GetDocumentTextAsync`, `UpdateDocumentAsync`) |
| `IDocumentImageService` | Store a picture for a written document (type from the bytes, size, a daily limit per teacher) and open it by the id of its file |
| `IResourceCoverService` | Covers of uploaded books: extract the missing EPUB covers, accept what the browser has drawn for a PDF (its first page) or a Markdown document (its beginning) |
| `IResourcePictureService` | The picture a teacher chooses for a resource: set or replace (type from the bytes, size, the right to edit), remove, take it from Wikipedia, PhET or YouTube (`IResourcePictureSource` per site) at once or in the background, count and queue the older links without one, keep a picture of the page itself (`ResourcePageShots` says which pages; the administration only fills missing pictures), and open it — or the cover of the file — for whoever may see the resource |
| `IVideoCheckService` | Ask YouTube about the videos (up to 50 ids per request): pictures of new ones, refresh, deleted and private videos, deletion of what is too old; the title and the author follow YouTube only while they are its own |
| `IReadingPositionService`, `IBookmarkService`, `IHighlightService` | The reader's saved page, bookmarks, highlights and notes; each user sees only their own |
| `IResourceImportService` | Parse and validate the CSV (`;` separated, UTF-8), match subjects and grades by name, find duplicates, import |
| `ICategoryService` | Subjects CRUD, unique names, no delete while in use |
| `IGradeLevelService` | Grades list, resource counts |
| `ILicenseService` | Licenses CRUD, URL and name validation, no delete while in use |
| `IFavoriteService` | Add, remove, paged list |
| `ICommentService` | Add, delete (author or administrator), paged list |
| `IReportService` | Create (one open report per user and content), moderation, delete reported content |
| `IOnlineLibraryService`, `ILibraryIconService` | Online library cards CRUD; download a library's site icon once and store it |
| `IResourceDiscoveryService` | "Find resources": search the fixed list of sources (one `IResourceSourceProvider` per source) and save the ticked suggestions through `IResourceService` |
| `ISectionService` | The question bank's section tree: create, rename, move (no cycles), delete when empty |
| `IQuestionBankService` | Questions in a section: create, edit (an answered question is edited in place and its attempts are regraded), delete, move to another section, import from Aiken or Moodle XML |
| `IQuizCompositionService` | What a quiz is made of (questions per topic, points) and what the bank offers for it, filtered by subject, grade, topic, type and text |
| `IQuestionImageService` | Pictures in a question's text: upload (type by content, size, at most 10), description, delete (the file goes when no question uses it) |
| `ILessonService` | The steps of a lesson: the path a viewer may see (hidden and closed steps marked for the teacher), the candidates to add from four tabs with search and paging, add (all or nothing, duplicates skipped, at most 30), remove, move up or down, note; only someone who may edit the lesson changes it |
| `IQuizService` | Create, edit, delete and publish quizzes (owner or administrator); validate questions of every type; grade practice; start, submit and grade exam attempts; record proctoring leaves; paged review of submissions |
| `IQuizItemService` | Compose a quiz from pinned questions and random draws, reorder the items, resolve them into the questions served to a student |
| `ISchoolClassService` | A teacher's classes |
| `IExamAssignmentService` | Assign a quiz to a class as an exam, generate its unique code, set its timing and grading, open and close it, release the results |
| `IExamMonitorService` | Live view of an exam for its teacher (answered questions, time left, leaves, online), one attempt's saved answers, submitting one or all unfinished attempts, letting an attempt continue on another device |
| `IExamAnalysisService` | Results of an exam per topic and per question, common wrong answers, the student × topic table, weak topics |
| `IPracticeService` | A signed-in student's practice runs: start or go on, save, submit, start over (archive, only the hard questions), the list of own runs and the progress shown on a course page |
| `ICourseService` | A course as one viewer sees it (topics and items, hidden ones only for its teachers); create, settings, archive, hide (administrator), delete with its own content; topics and items: add, move, hide, note, remove; where content "created in the course" goes |
| `ICourseCopyService` | A preview and a copy of a course: topics, own materials with their files, practices, exams and assignments; for another teacher only the public part, when the license allows it |
| `ICourseGroupService` | The groups of a course for its teachers: add, rename, delete (refused while a topic or an item is only for the group), put students in a group, choose the groups of a topic or an item |
| `ICourseGradebookService` | The students × exams and assignments table of a course for its teachers: states, points, grades, averages, groups (`GradebookCsv` writes it as a file) |
| `ICourseProgressService` | A student's own results, practice progress and work still to be done in a course |
| `ICourseCompletionService` | What a student has done in a course, the percent, the item to go on from and the nearest deadline; remembers the opened items and the marks of the materials |
| `ICourseMembershipService` | Members: the list (teachers only), search for users to add by name or e-mail, add, remove, approve, the course code and approval setting, join with a code or freely, leave, transfer to another teacher (administrator) |
| `ICourseAnnouncementService` | Announcements of a course: post, change, delete (its teachers), read (whoever sees the announcements topic) |
| `ICourseCatalogService` | The course list for a viewer: scopes, search, subject and grade filters, sorting, paging, counts per scope and subject — all starting from the courses the viewer may see |
| `ICourseExamService` | A course exam for a member: the entry page and starting (or going on with) the attempt under the member's name |
| `IAssignmentService` | Assignments of a course for its teachers: create in a topic, edit, open and close, attach PDF files, delete (not once work was handed in) |
| `ISubmissionService` | A student's own work: the draft and its files, hand in, replace, correct returned work; opening a file for those who may see it; the states on the course page |
| `IReviewService` | Handed-in work for the teacher: the list of students, one student's work, points and comment, return for correction, the next work that waits, the counts on the course page |
| `IGradeScaleService` | A teacher's grade scales: create, edit, delete (not while an exam or an assignment uses one) |
| `IAttemptGradingService` | The teacher's points and comment on one answer of a submitted attempt, and going back to the automatic points |
| `ICodeRunner` | Sends a program and its test inputs to the Jobe sandbox server (`JobeCodeRunner`); registered only when a server is configured |
| `ICodeCheckService` | "Check" of a program before submitting: runs the tests, counts the failed checks of an exam |
| `ICodeGradingService` | Grades the exam programs waiting in the queue; run by `CodeGradingWorker`, a hosted background service, and retried later when the sandbox is unreachable |
| `IQuestionExportService` | Write a section (with its subsections as categories) or a quiz as a Moodle XML file |
| `IUserService` | Roles, teacher approvals, account deletion |
| `IAccountFilesService` | The stored files that go away with a deleted account: found before it is deleted, removed after |
| `IStatisticsService` | Numbers for the admin dashboard |
| `IFileStorage` | Stores and serves uploaded file bytes outside the database, chosen by configuration: `LocalFileStorage` on a disk volume, or `OciObjectStorage` in an S3-compatible bucket (OCI Object Storage) |
| `IMarkdownRenderer` | Renders uploaded Markdown and questions written in Markdown to sanitized HTML (Markdig with raw HTML disabled, then HtmlSanitizer; only the `math`, `mermaid`, `language-graph` and `language-geometry` classes and the classes of the known code languages survive; graph and geometry blocks are then replaced with SVG written by `GraphSvgWriter` and `GeometrySvgWriter`, and code blocks are colored by `MarkdownCode`) |

Grading is a strategy per question type: each type has an `IQuestionGrader` (`SingleChoiceGrader`, `MultipleChoiceGrader`, `ShortAnswerGrader`, `NumericalGrader`, `MatchingGrader`, …) that turns a question and a submitted answer into the points earned. The graders are pure logic with no state, so `QuizGrading` only adds up their results, and a new type needs a new grader rather than changes to the others. Code is the exception: `CodeGrader` is asynchronous, because it waits for the sandbox, and its result is stored with the answer, so showing a result never runs the program again. Import and export of questions are pure as well: `AikenParser`, `MoodleXmlParser` and `MoodleXmlWriter`.

## Validation and security

- **Client and server validation**: data annotations with Bulgarian messages, jQuery validation in the browser, and the same rules enforced again in services.
- **Database constraints**: required fields and maximum lengths, unique indexes (license name, normalized resource URL in the catalog and per course), composite keys, foreign keys with restricted delete where data must not disappear.
- **SQL injection**: only EF Core and parameterized queries, no raw SQL.
- **XSS**: Razor encodes all output; links and iframes accept only `http` and `https`; user content is shown with `white-space: pre-line`. The one place HTML is emitted raw is Markdown (uploaded or written documents and question texts), which is first rendered with raw HTML disabled and then run through an HTML sanitizer. Formulas are drawn by KaTeX from the element's text, with `trust` off (no `\href` or `\includegraphics`) and size and macro-expansion limits. Diagrams are drawn by Mermaid with `securityLevel: "strict"`; pictures and embedded content are forbidden in labels, and links and external CSS `url(...)` are removed from the drawing, so a document never makes the reader's browser contact another site. Graph formulas are read by a small parser that only computes (no code is compiled or run), with limits on length, nesting, lines and points; geometry blocks have the same kind of parser and limits (points, figures, lines); the SVG holds only numbers and encoded text. Markdown attribute syntax (`{style=…}`, `{target=…}`) is turned off, and the only CSS the sanitizer keeps is `text-align` for table columns, so a document cannot cover the page with its own content or load a background from another site.
- **Uploads**: the file type is decided from the content (magic bytes for PDF and EPUB, a valid-UTF-8-text check for Markdown), never from the extension or the browser-supplied content type; a size limit and `RequestSizeLimit` cap the request (a reverse proxy in front must allow a little more: `client_max_body_size 60m;` in nginx), and the form refuses a larger file before sending it; storage keys are generated (never a user-supplied name) and validated so a key cannot escape the storage folder; served files set `X-Content-Type-Options: nosniff` and allow framing only by this site.
- **CSRF**: `AutoValidateAntiforgeryToken` is applied globally to every unsafe request.
- **Parameter tampering**: view models instead of entity binding, ownership and role checks in services, `[Authorize(Roles = ...)]` on controllers and on the whole Admin area. Each exam attempt is addressed by an unguessable GUID token in the URL, not a sequential id, so one student cannot open or submit another's attempt.
- **Anonymous exams**: students sit exams without an account, so the start, submit and proctoring-ping endpoints are open — but they are POST actions that still validate the antiforgery token, and they change nothing a signed-in user owns. The exam timer, the single-attempt rule and the proctoring limit are enforced on the server (it holds the start time, the code and the leave count); the browser scripts only show the clock and send pings, and a web page cannot truly prevent switching tabs. An unfinished attempt is resumed only in the browser that started it (an HttpOnly cookie keeps the attempts it started), so a classmate who knows a student's name and number cannot take the attempt over; the teacher can let it be resumed once from another device.
- **Quiz answers**: grading happens only on the server. The page a student solves never contains the correct answers: no accepted short answers, numbers or tolerances, and a matching question's lists carry answer texts, shuffled or in alphabetical order, never ids that would reveal the pairs. An option that does not belong to the question is treated as no answer. Short-answer patterns run with a regex timeout. For code questions only the example tests reach the page; hidden tests report only passed or failed. Only the teacher of the class (or an administrator) can change the points of an answer, within 0 and the question's points.
- **Running student code**: the web application never executes a program. Programs are sent to a separate Jobe sandbox server with a time limit per test, a CPU limit and an output limit; at most four runs go at a time, so open practice quizzes cannot flood the sandbox, and an exam allows at most 30 checks per question.
- **Courses**: a course the viewer may not see is treated as missing (404), also in the counts of the course list, which start from the visible courses only. A course's own material and practice quizzes are served only to those who may read the course, and only while they sit in an item and a topic shown to that viewer: not hidden, past their time and for their group. The rule is one SQL-translatable expression, and convention tests fail if a query for practice quizzes bypasses it or another class repeats it. The gradebook opens only for the course's teachers and administrators, and its exported cells that begin like a formula are escaped, since students write their own names. Only active student members start a course exam, and an attempt of another user is "not found". The member list and the e-mail addresses in it are shown only to the course's teachers and administrators; the search for new members needs at least 2 characters and is paged.
- **Students' work**: the files of a try open only for the student, the course's teachers and administrators ("not found" for everyone else, classmates included), and a draft only for the student. Files are accepted by their bytes (PDF, JPEG, PNG, WebP) up to 10 MB, kept under random names, and deleted with the account or the course. The text goes through the same Markdown sanitizing as documents. Convention tests check that every upload limits the size of the request and that no other service reads the files of students' work.
- **Pictures and readers**: question and resource pictures are accepted by their bytes (no SVG); a question picture is served with an unguessable id, the picture of a resource only to whoever may see the resource; bookmarks, highlights and reading positions answer only to their owner (someone else's id is "not found").
- **Outgoing requests**: the server only calls the fixed sources of "Find resources" and, for library icons, an address an administrator entered; `PublicNetworkGuard` allows public IP addresses only (checked after DNS and on every redirect), ports 80 and 443 only, with size and time limits, so the server cannot be made to reach its own network (SSRF).
- **XML**: imported Moodle XML, the Project Gutenberg catalog and the metadata inside EPUB files are read with DTDs forbidden, so no entity is expanded and no outside file or address is read (XXE).
- **Accounts**: the account locks for 5 minutes after 5 failed sign-ins.
- **Rate limits**: per minute, at most 30 sign-in or registration attempts from one address, 120 exam-code entries from one address, 20 code runs per signed-in user (120 per address for visitors), 10 comments or reports per user, 10 course codes per user (or address), 5 course copies per user, 20 searches of the outside sources per user, and for work on assignments 30 uploads and hand-ins and 240 draft saves and previews per user. The limits per address are generous because a whole class often shares the school's address; a refused request gets status 429 and the error page.
- **Headers and cookies**: `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy` and a Content-Security-Policy for framing, plugins, base URI and form targets; in Production every cookie is `Secure`; `AllowedHosts` limits the host names.
- **Size limits** on the CSV upload and the question import.

## Seeding

On start the app applies migrations and seeds reference data (only what is missing):

- grades 5 to 12,
- 31 subjects,
- 17 licenses (Creative Commons variants, public domain, MIT, Apache 2.0, GPL 2.0, the standard YouTube license, the GeoGebra license and others),
- 4 online libraries (only when the table is empty),
- roles, and the first administrator.

**Demo data** for development: accounts `admin`, `teacher`, `student` and `parent` at `@demo.local`, three lessons, comments, favorites and reports. It is added only in the `Development` environment and only when `Seed:DemoData` is `true`. The password comes from `Seed:DemoPassword`; set both with user secrets, they are not stored in the repository:

```
dotnet user-secrets set "Seed:DemoData" "true" --project SchoolLibrary.Web
dotnet user-secrets set "Seed:DemoPassword" "<a password>" --project SchoolLibrary.Web
```

## Tests and coverage

```
dotnet test SchoolLibrary.slnx
```

4418 tests (xUnit, Moq, EF Core InMemory). They cover every service (success and failure paths, including file upload validation, covers, chosen and found pictures, the file storage, the Markdown renderer and its sanitizing, the graph formula parser and SVG drawing, the geometry parser and drawing, code coloring, written documents and their pictures, safe XML reading, the readers' positions, bookmarks and highlights, visibility, the resource sources with fake HTTP responses, and the full quiz flow: the question bank, question pictures, questions written in Markdown, every question type and its grader, code questions against a fake sandbox, the background grading queue, import and export with import → export → import round trips (Markdown questions included), class exams, resuming an attempt only in its own browser, timing, grade scales, manual points, attempts and proctoring, live monitoring and analysis of exams, saved practice runs, and lesson steps; and courses: the access rules for every role and level, members and codes, topics and items, course-owned content and its visibility, course exams, practice progress, the course bar, showing from a date, groups, the gradebook and its file, the student's own progress, what is done and where to go on, and copying; assignments: drafts, files, handing in, replacing, returning, points and who may see what), seeders, DI registration, controllers (redirects, messages, permissions, file serving), security conventions, rate limits, error pages and helpers.

Line coverage measured with coverlet (`dotnet test -c Release --collect:"XPlat Code Coverage"`):

| Part | Coverage |
|---|---|
| `SchoolLibrary.Services` (the logic the assignment asks for), without source generated at build time (compiled regular expressions) | **97.7%** |
| `SchoolLibrary.Data` without generated migrations | 97.2% |
| `SchoolLibrary.Web` without compiled Razor views, Identity scaffolding and `Program.cs` | 92.9% |

The raw numbers per assembly are lower for Data (1.7%) and Web (53.8%) because generated migrations and compiled Razor views count as code; they are excluded above.

## Getting started

### Docker (recommended)

Requires Docker with Compose.

1. Copy `.env.example` to `.env` and set `POSTGRES_PASSWORD`.
2. Start the app with its own database:

   ```
   docker compose -f docker-compose.local.yml up --build
   ```

3. Open http://localhost:8081
4. Register. The first registered user becomes the administrator right away; no restart is needed.

### dotnet run

Requires the .NET 10 SDK and a PostgreSQL server.

1. Set the connection string with user secrets (it is not stored in the repository):

   ```
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=schoollibrary;Username=...;Password=..." --project SchoolLibrary.Web
   ```

2. Run:

   ```
   dotnet run --project SchoolLibrary.Web
   ```

Migrations are applied automatically on start. To work with migrations by hand:

```
dotnet tool restore
dotnet ef migrations add <Name> --project SchoolLibrary.Data --startup-project SchoolLibrary.Web
dotnet ef database update --project SchoolLibrary.Data --startup-project SchoolLibrary.Web
```

### Configuration

| Setting | Purpose |
|---|---|
| `ConnectionStrings__DefaultConnection` | PostgreSQL connection string (user secrets or environment) |
| `DataProtection__KeysPath` | Folder for cookie and antiforgery keys (a volume in Docker, so restarts keep users signed in) |
| `FileStorage__LocalPath` | Folder for uploaded files (a volume in Docker). Defaults to `App_Data/uploads` under the content root. Used when the provider is local |
| `FileStorage__Provider` | `Oci` keeps uploaded files in an S3-compatible bucket (OCI Object Storage), off the server's disk; any other value uses the local folder above |
| `FileStorage__Oci__Endpoint`, `__Region`, `__Bucket`, `__AccessKey`, `__SecretKey` | S3-compatible endpoint, region, bucket and Customer Secret Key, used only when the provider is `Oci` (secrets come from the environment and are never committed) |
| `YouTube__ApiKey` | YouTube Data API v3 key for "Find resources" and for the pictures and the checks of YouTube videos (user secrets or environment, never committed). Without it YouTube is not offered and videos keep the drawing |
| `CodeRunner__BaseUrl` | Address of the Jobe sandbox server that checks code questions (e.g. `http://jobe` on the Docker network). Without it code questions are not offered |
| `CodeRunner__ApiKey`, `__MaxConcurrentRuns`, `__TestTimeoutSeconds` | Optional: the Jobe API key (sent as `X-API-KEY`), how many programs run at a time (default 4), the time limit per test (default 5 s) |
| `AllowedHosts` | Host names the app answers to, separated by `;` (default `*`) |
| `Security__AllowInsecureCookies` | `true` only for a local stack opened over plain HTTP |
| `Seed__DemoData`, `Seed__DemoPassword` | Demo data, Development only |

## Deployment

The image is built for `linux/arm64` and `linux/amd64` (multi-stage Dockerfile). The production stack runs the app on `127.0.0.1:8080`; a reverse proxy (nginx) terminates TLS and forwards `Host`, `X-Forwarded-For` and `X-Forwarded-Proto`. PostgreSQL and the Jobe sandbox run as separate containers on a shared Docker network. The Data Protection keys are kept on a named volume, so they survive container rebuilds and restarts. Uploaded files are kept on a named volume as well, or, by setting `FileStorage__Provider=Oci`, in an S3-compatible bucket (OCI Object Storage) so they live off the server's disk.

```
docker network create schoolnet
docker network connect schoolnet postgres
cp .env.example .env        # fill in the connection string and AllowedHosts, then chmod 600 .env
docker compose up -d --build
```

`scripts/backup-db.sh` dumps the database and removes old dumps; run it from cron.

## Bulgarian voice for reading aloud

The readers use the voices installed in the browser and the operating system. When there is no
Bulgarian voice, the reader shows a message instead of reading with a voice for another language.
A Bulgarian voice can be added in several ways:

- **Windows:** Settings → Time & language → Speech → "Add voices" → Bulgarian. The Microsoft Ivan
  voice works offline in Chrome and Edge. Edge also offers the online voices Kalina and Borislav.
- **BGMTTS** ([github.com/Bradara/bgmtts-tools](https://github.com/Bradara/bgmtts-tools)): a free
  Bulgarian voice (female and male) based on the [bgmtts](https://huggingface.co/monydochev/bgmtts)
  model (MIT license). It runs entirely on the computer, offline, and the text is not sent anywhere.
  The files are in [Releases](https://github.com/Bradara/bgmtts-tools/releases):
  - *Chrome and Edge:* an extension. The voices "BGMTTS Симона" and "BGMTTS Симеон" appear in the
    reader's voice list. To install it, unzip the archive, open `chrome://extensions`, turn on
    "Developer mode" and choose "Load unpacked".
  - *Firefox:* the signed add-on (`.xpi`) is dropped onto the Firefox window. It reads selected text
    and whole pages with its own player, but does not appear as a voice in the site's reader,
    because Firefox has no API for that.
  - *Windows (all programs):* an installer that adds the voices to the system (SAPI 5). Firefox,
    Word, NVDA and Balabolka then see them, and in Firefox they also appear in the site's reader.
    Chrome and Edge do not list SAPI 5 voices, so there the extension is used.

## Writing documents locally

Markdown documents can be prepared offline in [Kate](https://kate-editor.org/) and uploaded later.
`tools/kate/install.sh` installs a syntax definition (formulas, `graph`, `geometry` and `mermaid`
blocks, with errors marked as you type), snippets that match the site's editor toolbar, and
**Tools → External Tools → SchoolLibrary → Преглед в SchoolLibrary**: a live preview in the browser,
rendered by the site's own renderer and refreshed on every save, with a list of what to fix before
uploading. A Kate plugin (`tools/kate-plugin`) shows the same preview in a side panel and refreshes
it while you type. See [tools/kate/README.md](tools/kate/README.md).

## Why PostgreSQL

The application is deployed on an ARM64 (Ampere) server, which SQL Server does not support. PostgreSQL with Npgsql runs there natively, is free and works the same on a developer machine through Docker. There is a single database provider; tests use the EF Core InMemory provider.
