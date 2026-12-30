# WinClean — Limpeza e Otimização para Windows com Auto-Update

Aplicativo nativo em **C# / .NET 8 (WPF)** para limpeza segura de arquivos temporários do Windows, otimizações rápidas e sistema completo de **auto-update** com **Velopack + GitHub Releases**.

## Funcionalidades

### 1. Limpeza Básica e Segura
- **Temporários do Usuário** (`%TEMP%`)
- **Temporários do Windows** (`C:\Windows\Temp`)
- **Cache Prefetch** (`C:\Windows\Prefetch`)
- **Lixeira do Windows** (via Win32 API)
- **Logs e Relatórios de Erro** (`CrashDumps`, `Minidump`, Windows Error Reporting)
- **Cache de Miniaturas e Ícones** (`thumbcache_*.db`, `iconcache_*.db`)
- **Análise prévia (dry-run)**: mostra o tamanho exato a liberar antes de excluir.
- **Proteção contra falhas**: pula automaticamente arquivos em uso pelo Windows e nunca segue links simbólicos (reparse points).
- **Elevação sob demanda**: botão **Ativar Modo Admin** na barra lateral para limpar pastas protegidas do sistema sem atrapalhar o auto-update silencioso.

### 2. Otimização Rápida
- Painel com uso de **Memória RAM**, **Disco do Sistema** e **Tempo Ligado**.
- **Limpar Cache DNS** (`ipconfig /flushdns`).
- **Otimizar Memória RAM** (libera working set de processos sem fechar seus programas).
- **Reiniciar Windows Explorer** (atualiza ícones, miniaturas e barra de tarefas).

### 3. Sistema de Auto-Update Automático (Velopack)
- Verifica novas versões automaticamente ao abrir o app.
- Ao detectar atualização, exibe um **banner no topo** com barra de progresso, baixa em segundo plano e inicia uma contagem regressiva rápida (5s) para **instalar e reiniciar automaticamente** (com botões **Atualizar Agora** e **Adiar**).
- Se adiado, a atualização é aplicada automaticamente quando o usuário fechar o aplicativo.
- Suporta **GitHub Releases** (produção) e **pasta/feed local** (para testar atualizações no próprio PC).

---

## Como configurar o Auto-Update no GitHub Releases

1. Crie um repositório no GitHub (por exemplo, `https://github.com/SEU-USUARIO/WinClean`).
2. Atualize o campo `GitHubRepoUrl` em `src/WinClean/appsettings.json` (ou pela aba **Atualizações** dentro do próprio app).
3. Envie o código para o GitHub:
   ```powershell
   git init
   git add .
   git commit -m "Versão inicial WinClean v1.0.0"
   git remote add origin https://github.com/SEU-USUARIO/WinClean.git
   git push -u origin main
   ```
4. Para lançar uma nova versão (ex: `1.0.1`), basta criar uma tag e enviar:
   ```powershell
   git tag v1.0.1
   git push origin v1.0.1
   ```
   O workflow em `.github/workflows/release.yml` executará os testes, compilará o aplicativo, gerará os pacotes Velopack (incluindo atualizações delta) e publicará automaticamente no **GitHub Releases**.

---

## Como empacotar e testar o Auto-Update localmente

1. Gere o instalador da versão `1.0.0`:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\release.ps1 -Version 1.0.0
   ```
2. Execute `Releases\WinClean-win-Setup.exe` para instalar o WinClean no seu Windows.
3. No WinClean instalado, abra a aba **Atualizações**, informe o caminho completo da pasta `Releases` no campo **Feed Local Opcional** e clique em **Salvar Configurações**.
4. Gere uma nova versão `1.0.1` na mesma pasta `Releases`:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\release.ps1 -Version 1.0.1
   ```
5. Reabra o WinClean (ou clique em **Verificar Atualizações**): ele detectará a `v1.0.1`, baixará automaticamente e reiniciará já atualizado!
