#pragma once

#include <KTextEditor/Plugin>

#include <QHash>
#include <QPointer>
#include <QTimer>
#include <QUrl>
#include <QWebEnginePage>

class QLabel;
class QNetworkAccessManager;
class QStackedWidget;
class QWebEngineProfile;
class QWebEngineView;

namespace KTextEditor
{
class Document;
class MainWindow;
class View;
}

/// The plugin: one per Kate process. It keeps what all windows share: the browser profile (one storage on
/// disk, so the chosen theme is remembered) and the pages of the documents in the running preview server.
class SlPreviewPlugin : public KTextEditor::Plugin
{
    Q_OBJECT

public:
    explicit SlPreviewPlugin(QObject *parent);

    QObject *createView(KTextEditor::MainWindow *mainWindow) override;

    QWebEngineProfile *profile();

    /// Local path of a document -> its page in sl-md-preview ("http://localhost:5190/doc/1/").
    QHash<QString, QUrl> pages;

private:
    QWebEngineProfile *m_profile = nullptr;
};

/// The page in the panel: it stays on the preview server; any other address opens in the usual browser.
class SlPreviewPage : public QWebEnginePage
{
    Q_OBJECT

public:
    using QWebEnginePage::QWebEnginePage;

protected:
    bool acceptNavigationRequest(const QUrl &url, NavigationType type, bool isMainFrame) override;
};

/// The panel of one Kate window: follows the active document, shows its preview and, while typing,
/// sends the unsaved text to the preview server.
class SlPreviewView : public QObject
{
    Q_OBJECT

public:
    SlPreviewView(SlPreviewPlugin *plugin, KTextEditor::MainWindow *mainWindow);
    ~SlPreviewView() override;

protected:
    bool eventFilter(QObject *watched, QEvent *event) override;

private:
    void setDocument(KTextEditor::Document *document);
    void refresh();
    void openInServer(const QString &path);
    void showPage(const QUrl &page);
    void showMessage(const QString &text);
    void scheduleDraft();
    void sendDraft();
    void dropDraft(KTextEditor::Document *document);
    void checkServer();
    void forget(const QString &path);
    bool isShown() const;

    static QString markdownPath(KTextEditor::Document *document);
    static QString findProgram();

    SlPreviewPlugin *m_plugin;
    KTextEditor::MainWindow *m_mainWindow;
    QPointer<QWidget> m_toolView;
    QStackedWidget *m_stack = nullptr;
    QLabel *m_message = nullptr;
    QWebEngineView *m_web = nullptr;
    QNetworkAccessManager *m_network = nullptr;
    QPointer<KTextEditor::Document> m_document;
    QMetaObject::Connection m_textChanged;
    QUrl m_shown;
    QString m_opening;
    QTimer m_draftTimer;
    bool m_retried = false;
};
