## KT Game Booster 1.0.12

Atualização do canal v1.0-relaunch para Windows 10/11 x64. Os nomes dos pacotes e arquivos SHA-256 continuam compatíveis com o atualizador da versão anterior.

### O que mudou

- O atualizador consulta e baixa os arquivos por HTTPS, sem chamar o GitHub CLI ou usar credenciais em ambiente elevado. Limita tempo e tamanho e confere o SHA-256 antes de aceitar o pacote.
- A instalação atualiza só o executável, preserva **gamemode.toml** e **profiles/** e volta ao EXE anterior se não conseguir iniciar o novo imediatamente. Um backup **.previous** fica disponível para recuperação manual.
- O painel valida os bytes do motor incorporado, instala a DLL de forma atômica se for necessário e interrompe a abertura se não puder carregar a cópia verificada. Dependências nativas são buscadas no System32.
- Novas otimizações não começam se o Windows não conseguir inspecionar o journal de recuperação por motivos como acesso negado.
- O CI Windows x64 verifica a estrutura do ZIP oficial, o carregamento do motor compilado, o rollback em arquivos de teste, as versões dos binários e os três arquivos SHA-256.

### Como atualizar

Escolha o instalador, EXE portátil ou ZIP abaixo e compare o SHA-256 com o arquivo correspondente antes de executar. Se usa o portátil anterior com nome diferente de **KTGameBooster.exe**, prefira a atualização manual pelo arquivo oficial. Faça cópia de qualquer configuração personalizada antes de atualizar.

O SHA-256 comprova a integridade do arquivo em relação ao que foi publicado. Não é uma assinatura Authenticode nem substitui um teste completo de atualização num Windows instalado.
