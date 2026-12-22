#include "slpreviewplugin.h"

#include <KPluginFactory>
#include <KTextEditor/Document>
#include <KTextEditor/MainWindow>
#include <KTextEditor/View>

#include <QDesktopServices>
#include <QDir>
#include <QEvent>
#include <QFileInfo>
#include <QIcon>
#include <QLabel>
#include <QLayout>
#include <QNetworkAccessManager>
#include <QNetworkReply>
#include <QNetworkRequest>
#include <QProcess>
#include <QStackedWidget>
#include <QStandardPaths>
#include <QUrlQuery>
#include <QVBoxLayout>
#include <QWebEngineProfile>
#include <QWebEngineView>

K_PLUGIN_FACTORY_WITH_JSON(SlPreviewPluginFactory, "slpreviewplugin.json", registerPlugin<SlPreviewPlugin>();)

namespace
{
// The header that the preview server asks for on every request that changes something
constexpr char PreviewHeader[] = "X-SL-Preview";
// How long to wait after the last key press before sending the text
constexpr int DraftDelayMs = 300;

bool isLoopback(const QUrl &url)
{
    return url.scheme() == QLatin1String("http")
        && (url.host() == QLatin1String("localhost") || url.host() == QLatin1String("127.0.0.1"));
}
}

// ---------- plugin ----------

SlPreviewPlugin::SlPreviewPlugin(QObject *parent)
    : KTextEditor::Plugin(parent)
{
}

QObject *SlPreviewPlugin::createView(KTextEditor::MainWindow *mainWindow)
{
    return new SlPreviewView(this, mainWindow);
}

QWebEngineProfile *SlPreviewPlugin::profile()
{
    if (!m_profile) {
        // A named profile keeps its storage on disk (the theme chosen in the panel)
        m_profile = new QWebEngineProfile(QStringLiteral("schoollibrary-preview"), this);
    }
    return m_profile;
}

// ---------- page ----------

bool SlPreviewPage::acceptNavigationRequest(const QUrl &url, NavigationType type, bool isMainFrame)
{
    if (isLoopback(url)) {
        return true;
    }

    // A link (or a site address the server sends on) opens in the usual browser, not in the panel
    const bool web = url.scheme() == QLatin1String("https") || url.scheme() == QLatin1String("http")
        || url.scheme() == QLatin1String("mailto");
    if (isMainFrame && web && (type == NavigationTypeLinkClicked || type == NavigationTypeRedirect)) {
        QDesktopServices::openUrl(url);
    }
    return false;
}

// ---------- panel ----------

SlPreviewView::SlPreviewView(SlPreviewPlugin *plugin, KTextEditor::MainWindow *mainWindow)
    : QObject(mainWindow)
    , m_plugin(plugin)
    , m_mainWindow(mainWindow)
{
    m_toolView = mainWindow->createToolView(plugin,
                                            QStringLiteral("slpreviewplugin"),
                                            KTextEditor::MainWindow::Right,
                                            QIcon::fromTheme(QStringLiteral("document-preview")),
                                            QStringLiteral("Преглед SchoolLibrary"));

    m_message = new QLabel;
    m_message->setWordWrap(true);
    m_message->setAlignment(Qt::AlignCenter);
    m_message->setMargin(16);
    m_message->setTextInteractionFlags(Qt::TextSelectableByMouse);

    m_web = new QWebEngineView;
    m_web->setPage(new SlPreviewPage(plugin->profile(), m_web));

    m_stack = new QStackedWidget(m_toolView);
    m_stack->addWidget(m_message);
    m_stack->addWidget(m_web);

    if (!m_toolView->layout()) {
        new QVBoxLayout(m_toolView);
    }
    m_toolView->layout()->setContentsMargins(0, 0, 0, 0);
    m_toolView->layout()->addWidget(m_stack);
    m_toolView->installEventFilter(this);

    m_network = new QNetworkAccessManager(this);

    m_draftTimer.setSingleShot(true);
    m_draftTimer.setInterval(DraftDelayMs);
    connect(&m_draftTimer, &QTimer::timeout, this, &SlPreviewView::sendDraft);

    connect(m_web, &QWebEngineView::loadFinished, this, [this](bool ok) {
        if (!ok) {
            checkServer();
        }
    });

    connect(mainWindow, &KTextEditor::MainWindow::viewChanged, this, [this](KTextEditor::View *view) {
        setDocument(view ? view->document() : nullptr);
    });

    KTextEditor::View *view = mainWindow->activeView();
    setDocument(view ? view->document() : nullptr);
}

SlPreviewView::~SlPreviewView()
{
    delete m_toolView;
}

bool SlPreviewView::eventFilter(QObject *watched, QEvent *event)
{
    // The panel was opened: show the document that is active now
    if (watched == m_toolView && event->type() == QEvent::Show) {
        QTimer::singleShot(0, this, &SlPreviewView::refresh);
    }
    return QObject::eventFilter(watched, event);
}

bool SlPreviewView::isShown() const
{
    return m_toolView && m_toolView->isVisible();
}

void SlPreviewView::setDocument(KTextEditor::Document *document)
{
    if (document == m_document) {
        return;
    }

    disconnect(m_textChanged);
    m_draftTimer.stop();
    m_document = document;

    if (document) {
        m_textChanged = connect(document, &KTextEditor::Document::textChanged, this, &SlPreviewView::scheduleDraft);
        // "Save as" gives the document a path (or a new one)
        connect(document, &KTextEditor::Document::documentUrlChanged, this, &SlPreviewView::refresh, Qt::UniqueConnection);
        connect(document, &KTextEditor::Document::aboutToClose, this, &SlPreviewView::dropDraft, Qt::UniqueConnection);
    }

    refresh();
}

QString SlPreviewView::markdownPath(KTextEditor::Document *document)
{
    if (!document || !document->url().isLocalFile()) {
        return {};
    }

    const QString path = document->url().toLocalFile();
    const QString suffix = QFileInfo(path).suffix().toLower();
    return suffix == QLatin1String("md") || suffix == QLatin1String("markdown") ? path : QString();
}

QString SlPreviewView::findProgram()
{
    const QString name = QStringLiteral("sl-md-preview");
    const QString local = QStandardPaths::findExecutable(name, {QDir::homePath() + QStringLiteral("/.local/bin")});
    return local.isEmpty() ? QStandardPaths::findExecutable(name) : local;
}

void SlPreviewView::showMessage(const QString &text)
{
    m_message->setText(text);
    m_stack->setCurrentWidget(m_message);
}

void SlPreviewView::refresh()
{
    if (!isShown()) {
        return;
    }

    if (!m_document) {
        showMessage(QStringLiteral("Няма отворен документ."));
        return;
    }

    const QString path = markdownPath(m_document);
    if (path.isEmpty()) {
        const bool markdown = m_document->highlightingMode().contains(QLatin1String("Markdown"));
        showMessage(markdown ? QStringLiteral("Запишете документа като .md файл, за да се покаже прегледът.")
                             : QStringLiteral("Прегледът показва Markdown документи (.md)."));
        return;
    }

    const QUrl page = m_plugin->pages.value(path);
    if (!page.isValid()) {
        openInServer(path);
        return;
    }

    showPage(page);
    if (m_document->isModified()) {
        scheduleDraft();
    }
}

void SlPreviewView::openInServer(const QString &path)
{
    if (m_opening == path) {
        return;
    }

    const QString program = findProgram();
    if (program.isEmpty()) {
        showMessage(QStringLiteral("Не е намерена програмата sl-md-preview.\nПуснете tools/kate/install.sh от SchoolLibrary."));
        return;
    }

    m_opening = path;
    showMessage(QStringLiteral("Зареждане…"));

    // sl-md-preview starts the server when it is not running, opens the file in it and prints its page
    auto *process = new QProcess(this);
    connect(process, &QProcess::finished, this, [this, process, path](int code, QProcess::ExitStatus status) {
        process->deleteLater();
        if (m_opening == path) {
            m_opening.clear();
        }

        const QStringList lines = QString::fromUtf8(process->readAllStandardOutput()).trimmed().split(QLatin1Char('\n'));
        const QUrl page(lines.last().trimmed());
        if (status != QProcess::NormalExit || code != 0 || !isLoopback(page)) {
            const QString error = QString::fromUtf8(process->readAllStandardError()).trimmed();
            showMessage(QStringLiteral("Прегледът не може да се отвори.\n") + error);
            return;
        }

        m_plugin->pages.insert(path, page);
        m_retried = false;
        if (markdownPath(m_document) == path) {
            showPage(page);
            if (m_document->isModified()) {
                sendDraft();
            }
        }
    });
    process->start(program, {QStringLiteral("--no-browser"), path});
}

void SlPreviewView::showPage(const QUrl &page)
{
    m_stack->setCurrentWidget(m_web);
    if (m_shown == page) {
        return;
    }

    m_shown = page;

    // The page starts in the editor's light or dark look, until a theme is chosen in the panel
    const bool dark = m_toolView->palette().color(QPalette::Window).lightness() < 128;
    QUrl url(page);
    QUrlQuery query;
    query.addQueryItem(QStringLiteral("embed"), QStringLiteral("1"));
    query.addQueryItem(QStringLiteral("theme"), dark ? QStringLiteral("dark") : QStringLiteral("light"));
    url.setQuery(query);
    m_web->load(url);
}

void SlPreviewView::scheduleDraft()
{
    if (isShown() && m_plugin->pages.contains(markdownPath(m_document))) {
        m_draftTimer.start();
    }
}

void SlPreviewView::sendDraft()
{
    const QString path = markdownPath(m_document);
    const QUrl page = m_plugin->pages.value(path);
    if (!page.isValid()) {
        return;
    }

    QNetworkRequest request(page.resolved(QUrl(QStringLiteral("_draft"))));
    request.setRawHeader(PreviewHeader, "1");
    request.setHeader(QNetworkRequest::ContentTypeHeader, QStringLiteral("text/plain; charset=utf-8"));

    QNetworkReply *reply = m_network->post(request, m_document->text().toUtf8());
    connect(reply, &QNetworkReply::finished, this, [this, reply, path] {
        reply->deleteLater();
        const auto error = reply->error();
        // The server stopped (idle) or was restarted (the document has another page there): open it again
        if (error == QNetworkReply::ConnectionRefusedError || error == QNetworkReply::ContentNotFoundError) {
            forget(path);
            refresh();
        }
    });
}

void SlPreviewView::dropDraft(KTextEditor::Document *document)
{
    // Closing without saving: the preview goes back to the file
    const QUrl page = m_plugin->pages.value(markdownPath(document));
    if (page.isValid() && document->isModified()) {
        QNetworkRequest request(page.resolved(QUrl(QStringLiteral("_draft"))));
        request.setRawHeader(PreviewHeader, "1");
        QNetworkReply *reply = m_network->deleteResource(request);
        connect(reply, &QNetworkReply::finished, reply, &QObject::deleteLater);
    }
}

void SlPreviewView::forget(const QString &path)
{
    if (m_plugin->pages.value(path) == m_shown) {
        m_shown.clear();
    }
    m_plugin->pages.remove(path);
}

void SlPreviewView::checkServer()
{
    // A page that did not load: when the server is gone, start it and open the document again (once)
    const QUrl shown = m_shown;
    if (!shown.isValid()) {
        return;
    }

    QNetworkReply *reply = m_network->get(QNetworkRequest(shown.resolved(QUrl(QStringLiteral("/api/ping")))));
    connect(reply, &QNetworkReply::finished, this, [this, reply, shown] {
        reply->deleteLater();
        if (reply->error() == QNetworkReply::NoError || shown != m_shown) {
            return;
        }

        const QString path = m_plugin->pages.key(shown);
        forget(path);
        if (m_retried) {
            showMessage(QStringLiteral("Прегледът не отговаря. Вижте ~/.cache/sl-md-preview.log"));
            return;
        }
        m_retried = true;
        refresh();
    });
}

#include "slpreviewplugin.moc"
