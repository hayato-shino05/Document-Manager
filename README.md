<div align="center">

# Document Manager

学習資料と業務文書をローカルで整理する Avalonia デスクトップアプリケーションです。

[![.NET](https://img.shields.io/badge/9.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Avalonia](https://img.shields.io/badge/Avalonia-11.2.7-7C3AED?style=for-the-badge)](https://avaloniaui.net/)
[![SQLite](https://img.shields.io/badge/SQLite-Local_DB-003B57?style=for-the-badge&logo=sqlite&logoColor=white)](https://www.sqlite.org/)
[![Desktop](https://img.shields.io/badge/Platform-Desktop-0F172A?style=for-the-badge)](https://github.com/hayato-shino05/study-document-manager)

[![Version](https://img.shields.io/badge/Version-4.2.0-14B8A6?style=for-the-badge)](https://github.com/hayato-shino05/Document-Manager/releases)
[![Downloads before v4.0.0](https://img.shields.io/badge/Downloads%20before%20v4.0.0-180-64748B?style=for-the-badge&logo=github&logoColor=white)](https://github.com/hayato-shino05/Document-Manager/releases)
[![Downloads](https://img.shields.io/github/downloads/hayato-shino05/Document-Manager/total.svg?style=for-the-badge&label=Downloads&color=14B8A6&logo=github&logoColor=white)](https://github.com/hayato-shino05/Document-Manager/releases)
[![License](https://img.shields.io/badge/License-MIT-F59E0B?style=for-the-badge&logo=opensourceinitiative&logoColor=white)](LICENSE)
[![Stars](https://img.shields.io/github/stars/hayato-shino05/Document-Manager?style=for-the-badge&color=EF4444&logo=github&logoColor=white)](https://github.com/hayato-shino05/Document-Manager)

<img src="./StudyDocumentManager/Assets/Brand/banner.png" alt="Document Manager banner" width="100%" />

</div>

<p align="center">
  <img src="./assets/screenshots/04_01_MainWindow_Dashboard.png" alt="Document Manager のメイン画面（ダッシュボード）" width="92%" />
</p>

## 概要

Document Manager は、ローカルの SQLite データベースを使って文書を整理するデスクトップアプリケーションです。検索、分類、期限管理、コレクション管理、レポート表示までを 1 つのアプリケーションで扱えます。

現在の実装は Avalonia 11.2.7 と .NET 9.0 をベースにしており、表示層は MVVM、データ永続化は `Microsoft.Data.Sqlite` を使っています。日本語を既定ロケールとし、日本語、英語、ベトナム語、中国語の 4 言語を UI から切り替えられます。言語設定は SQLite の `app_settings` に保存します。初回起動時にはオンボーディングガイドが表示されます。

## 主な機能

- 文書の追加、編集、削除、検索、複合フィルター、最近開いた文書の一覧
- 保存済み検索（スマートビュー）による検索条件の再利用
- 学生ワークスペース（コース・学期・課題管理）とオフィスワークスペース（機密レベルと期限リマインダー）
- 監視フォルダーとインポート受信箱による自動取り込み、一括インポート
- カテゴリ、文書タイプ、コレクション、関連文書、個人メモによる整理
- 重要フラグ、期限管理、ごみ箱（一括復元・完全削除）
- 重複検出とマージレビュー、SHA-256 によるファイル整合性チェック
- Undo（削除・マージ・コレクション操作の取り消し）
- バージョン付きバックアップとリカバリーセンター、個人文書の ZIP アーカイブ出入力
- レポート画面と TreeMap による容量・件数の可視化
- CSV エクスポートとデータベースのバックアップ／復元
- 21 個のグローバルショートカットと初回オンボーディングガイド
- 日本語、英語、ベトナム語、中国語の UI リアルタイム切り替え

## 画面紹介

<table align="center">
  <tr>
    <td width="50%" align="center"><img src="./assets/screenshots/01_16_TreeMap.png" alt="文書構成マップ" width="96%" /></td>
    <td width="50%" align="center"><img src="./assets/screenshots/01_14_Report.png" alt="統計レポート" width="96%" /></td>
  </tr>
  <tr>
    <td align="center"><b>文書構成マップ</b></td>
    <td align="center"><b>統計レポート</b></td>
  </tr>
  <tr>
    <td width="50%" align="center"><img src="./assets/screenshots/01_19_OfficeWorkspace.png" alt="個人業務・契約管理" width="96%" /></td>
    <td width="50%" align="center"><img src="./assets/screenshots/01_18_StudentWorkspace.png" alt="学生ワークスペース" width="96%" /></td>
  </tr>
  <tr>
    <td align="center"><b>個人業務・契約管理</b></td>
    <td align="center"><b>学生ワークスペース</b></td>
  </tr>
  <tr>
    <td width="50%" align="center"><img src="./assets/screenshots/01_03_CategoryManagement.png" alt="カテゴリ管理" width="96%" /></td>
    <td width="50%" align="center"><img src="./assets/screenshots/02_06_Dialog_AddDocument.png" alt="文書追加ダイアログ" width="96%" /></td>
  </tr>
  <tr>
    <td align="center"><b>カテゴリ管理</b></td>
    <td align="center"><b>文書追加ダイアログ</b></td>
  </tr>
</table>

## 技術スタック

| 項目 | 内容 |
| --- | --- |
| UI | Avalonia 11.2.7 |
| Runtime | .NET 9.0 |
| Pattern | MVVM（`CommunityToolkit.Mvvm`） |
| DI | `Microsoft.Extensions.DependencyInjection` |
| Database | SQLite（`Microsoft.Data.Sqlite`） |
| Localization | resx 4 ファイル（日本語・英語・ベトナム語・中国語） |
| Tests | xUnit |

## セットアップ

### 前提条件

- .NET 9 SDK
- Git

### 取得

```bash
git clone https://github.com/hayato-shino05/study-document-manager.git
cd study-document-manager
```

### 起動

```powershell
dotnet run --project "StudyDocumentManager\StudyDocumentManager.csproj"
```

## ビルドとテスト

```powershell
dotnet build "StudyDocumentManager.sln" -c Debug
dotnet test "StudyDocumentManager.Tests\StudyDocumentManager.Tests.csproj" -c Debug
```

テストスイートは xUnit ベースで、データベース、repository、model/service の自動検証を行います。CI は build と test を実行し、成果物を artifact として保存します。Dashboard の deferred lifecycle、drag/drop の event bridge、native dialog、restore 後の再オープンなど、デスクトップ実行が必要な項目は手動確認の対象です。

## Windows セットアップの作成

利用者向けの setup EXE は self-contained publish から生成します。

```powershell
.\scripts\build-windows-setup.ps1 -Configuration Release
```

生成物:

- publish: `artifacts\publish\win-x64\`
- setup EXE: `artifacts\installer\document-manager.exe`

この setup は .NET Framework 4.8 を要求せず、`win-x64` 向け自己完結型の Windows アプリとして配布します。

## Linux（Debian/Ubuntu）パッケージ

初期サポートは Debian/Ubuntu の `linux-x64`（amd64）向けです。自己完結型 publish を含む `.deb` パッケージは、Linux 環境で次のコマンドから作成します。

```bash
bash ./scripts/build-debian-package.sh
```

生成物は `artifacts/installer/` に作成されます。Debian/Ubuntu では生成した versioned package と SHA-256 checksum を取得して検証します。

```bash
package="artifacts/installer/document-manager_${version}_amd64.deb"
test -n "$package"
sha256sum "$package"
sudo apt install "$package"
```

タグ付き Release では `document-manager_${version}_amd64.deb` と対応する `.sha256` が release assets として公開されます。インストール後の lifecycle 検証は `.github/workflows/linux-deb-lifecycle.yml` を参照してください。workflow は versioned Release asset の URL と SHA-256 を `workflow_dispatch` で受け取り、checksum と package metadata を検証してから install、`xvfb-run` 下の launch/database initialization、purge、application files の消失、user database の存続を fail-closed で確認します。

アプリケーション本体は `/usr/lib/document-manager/`、起動コマンドは `/usr/bin/document-manager` に配置されます。ユーザーデータはパッケージ領域に書き込みません。データベースは `XDG_DATA_HOME` または `$HOME/.local/share` 配下の `StudyDocumentManager/data/study_documents.db` に保存されます。

現時点では Debian/Ubuntu の amd64 を対象とします。ARM、AppImage、Flatpak、Snap、RPM、リポジトリ署名、Linux 向け自動更新は提供していません。Avalonia の native 依存関係はホスト環境が提供する必要があり、Wayland/X11 の実行互換性や native dialog は CI のパッケージ検証だけでは保証しません。

## プロジェクト構成

| プロジェクト | 役割 |
| --- | --- |
| `StudyDocumentManager` | Avalonia UI、画面モデル、サービス、テーマ |
| `StudyDocumentManager.Core` | エンティティ、DTO、契約、共通ロジック |
| `StudyDocumentManager.Data` | SQLite、スキーマ、マイグレーション、リポジトリ |
| `StudyDocumentManager.Tests` | xUnit テスト |

詳細な構成とデータベース仕様は、[DATABASE.md](./DATABASE.md)、[CONTRIBUTING.md](./CONTRIBUTING.md) を参照してください。

## 貢献

開発フロー、ビルド、テスト、PR 作成のガイドは [CONTRIBUTING.md](./CONTRIBUTING.md) を参照してください。

## ライセンス

このプロジェクトは [MIT License](./LICENSE) の下で公開しています。
