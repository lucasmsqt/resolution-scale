# Tela Útil

Aplicativo portátil para Windows 10/11 x64 que ajusta a resolução e posiciona a imagem na parte utilizável do monitor. O driver da placa de vídeo é identificado automaticamente. A interface usa as mesmas orientações para todos os fabricantes e mostra apenas os recursos disponíveis na conexão selecionada.

## Baixar

[**Baixar TelaUtil.exe**](https://github.com/lucasmsqt/resolution-scale/releases/latest/download/TelaUtil.exe) · [Pacote ZIP](https://github.com/lucasmsqt/resolution-scale/releases/latest/download/TelaUtil-Windows-x64.zip) · [Todas as versões](https://github.com/lucasmsqt/resolution-scale/releases)

O executável é portátil. No ZIP, extraia os arquivos e abra `TelaUtil.exe`. Os arquivos disponíveis nas releases são compilados automaticamente a partir do código publicado neste repositório.

## Usar

1. Abra `TelaUtil.exe` e escolha o monitor.
2. Arraste as bordas da prévia ou digite a largura e a altura. A largura deve ser múltipla de 8.
3. Para manter a imagem à esquerda, clique em **Testar à esquerda**. Confira o resultado e confirme em até 15 segundos.
4. Para cadastrar uma resolução, use **Cadastrar no Windows**. Quando o driver exigir um teste antes de salvar, o botão aparece como **Cadastrar e testar**; confirme em **Salvar e manter** para concluir o cadastro.
5. Para aplicar uma resolução já cadastrada, use **Testar resolução** e depois **Manter resolução**.

Comece em 60 Hz ao cadastrar um modo novo. O posicionamento à esquerda preserva a frequência física atual do monitor. Sem confirmação, os testes revertem automaticamente.

Na NVIDIA, o teste parte da resolução nativa do painel, inclusive quando uma resolução personalizada já está ativa. Se o driver recusar o recorte, você poderá testar uma área útil à esquerda para janelas maximizadas. Nesse caso, mantenha o Tela Útil aberto. A barra de tarefas e os aplicativos em tela cheia continuam usando o painel inteiro. **Ctrl + Alt + R** restaura a configuração anterior.

**Exibição do Windows** abre as configurações de vídeo. Se essa tela já estava aberta durante o cadastro, feche e reabra para atualizar a lista. As frequências podem aparecer em configurações avançadas ou em **Propriedades do adaptador → Listar todos os modos**.

## Jogos que ignoram o alinhamento

Alguns jogos substituem o posicionamento do desktop. Para eles, use o painel **Jogos que ignoram o alinhamento**:

1. Se necessário, escolha **Janela** nas opções do jogo.
2. Selecione a janela do jogo no Tela Útil e clique em **Encaixar jogo à esquerda**.
3. Confira a imagem e confirme em **Manter jogo fixado** em até 15 segundos.
4. Deixe o Tela Útil aberto durante o uso.

Esse modo usa o sinal físico completo na resolução nativa e encaixa a janela menor na área esquerda. Ele remove a moldura externa da janela e limita a área útil dos programas. Pode funcionar também com janela sem bordas, conforme o comportamento do jogo. Tela cheia exclusiva precisa ser desativada nas opções do próprio jogo.

**Restaurar jogo**, **Ctrl + Alt + G**, fechar o Tela Útil ou encerrar o jogo restauram o estado anterior. Com o jogo em foco e sem um ajuste ativo, **Ctrl + Alt + G** inicia o encaixe usando o tamanho do editor.

O modo atua na janela selecionada, sem injetar código no jogo. Se o jogo insistir em substituir a posição, o ajuste é interrompido. Jogos com restrições de acesso podem impedir o controle da janela.

O encaixe foi validado no Gears of War: E-Day em execução: janela de 2176 × 1440 na posição (0, 0), com desktop nativo de 2560 × 1440 a 165 Hz. O usuário confirmou no monitor que o jogo permaneceu à esquerda ao recuperar o foco.

## Escala e posição

Uma resolução menor pode ser esticada ou centralizada pelo monitor ou pelo driver. A prévia representa o tamanho escolhido; a posição física precisa ser conferida no teste.

Quando disponíveis, **Opções de escala → Não esticar** ativa a escala centralizada e salva a configuração anterior para **Restaurar escala anterior**. Centralizar evita a expansão da imagem, mas não a encosta à esquerda. Para isso, use **Testar à esquerda** ou o encaixe da janela do jogo.

Os controles dependem do suporte do driver e da conexão. Uma opção indisponível não é apresentada como se estivesse funcionando.

## Restauração e perfis

- **Ctrl + Alt + R** restaura um ajuste ativo. Fora de um teste, restaura a configuração inicial da abertura atual.
- **Restaurar resolução inicial** oferece um teste antes de salvar a mudança.
- **Excluir criada** remove somente resoluções registradas pelo programa e não permite excluir a resolução ativa.
- Os perfis e os dados de restauração ficam em `%LOCALAPPDATA%\TelaUtil`.

Um processo separado acompanha cada teste. O contador da interface é de 15 segundos e o limite independente é de 20 segundos desde o início da operação. Se a janela travar ou o programa encerrar, a configuração anterior será restaurada. Uma restauração interrompida é retomada na próxima abertura.

A gravação de modos para depois de reiniciar depende do driver. Se ele não confirmar essa gravação, o programa informa e mantém o perfil para recriar o modo quando necessário. Não é preciso reiniciar para testar resoluções já listadas no Windows. A frequência não é reduzida automaticamente quando um cadastro é recusado.

## Compatibilidade

Windows 10/11 x64, .NET Framework 4.8 e um driver de vídeo compatível. O cadastro de novos modos está implementado para AMD e NVIDIA, incluindo a integração destinada à GTX 1070. O monitor precisa estar conectado à saída controlada pela placa correspondente. Em computadores com mais de uma GPU, cada monitor pode oferecer recursos diferentes.

A integração foi validada em hardware com a Radeon RX 6700 XT e o Odyssey G5. Na GeForce GTX 1070 com driver 582.78, o cálculo de 2048 × 1440 a 60 Hz foi validado na placa. A aplicação, o salvamento e a reversão do modo nessa GPU foram testados em simulação. Para outros fabricantes, os recursos gerais do Windows podem continuar disponíveis.

O programa é portátil. Não precisa de SDK nem de DLLs copiadas manualmente: utiliza as bibliotecas do driver instalado. O cadastro exige orientação Paisagem. Não altera overclock ou EDID diretamente no Registro. Se o driver exigir elevação, a mensagem orienta abrir como administrador.

## Compilar e verificar

O GitHub Actions compila e testa a integração sem hardware a cada push em `main` e em pull requests. Uma tag como `v1.0.0` gera uma release com `.exe`, ZIP e hashes SHA-256. Tags com sufixo, como `v1.1.0-beta.1`, geram pré-releases. Também é possível executar a compilação manualmente pela aba Actions.

Para publicar uma nova versão, envie uma tag de versão do commit desejado:

```powershell
git tag v1.0.1
git push origin v1.0.1
```

Para gerar localmente os mesmos arquivos da release, use `powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1 -Version 1.0.0`. Os resultados ficam em `artifacts`. Os binários gerados não são versionados no Git.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\test-nvidia.ps1
```

O segundo comando simula o protocolo do driver, sem mudar a resolução. Verifica as estruturas nativas, associação do monitor, teste/cancelamento/salvamento, exclusão do modo exato e tratamento de erros. Não substitui a validação em hardware.

Os testes abaixo alteram temporariamente a configuração do desktop ou de uma janela de teste. Execute sem outro ajuste ativo:

- `test.ps1`: confirmação, reversão, expiração, encerramento inesperado e dados de restauração.
- `test.ps1 -Driver`: cadastro temporário de 2032 × 1440 a 60 Hz, verificação no Windows e exclusão, preservando a resolução ativa.
- `test.ps1 -HighRefresh`: regressão do cadastro de alta frequência com um modo temporário de 2160 × 1440 a 165 Hz no hardware compatível deste projeto.
- `test-layout.ps1`: posicionamento temporário de 2048 × 1440, salvamento e restauração no monitor de 2560 × 1440 deste projeto.
- `test-game.ps1`: posição, tamanho, moldura e identidade de uma janela de teste própria.
- `test-game.ps1 -Session`: também verifica desktop nativo, área útil e restauração independente do modo para jogos.

Os testes que cadastram modos recusam sobrescrever uma resolução já existente. Os testes de janela não modificam um jogo real.

## Referências técnicas

- [Configuração de exibição do Windows](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-changedisplaysettingsexw)
- [Posicionamento da imagem do desktop](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/ns-wingdi-displayconfig_desktop_image_info)
- [API de resoluções do driver AMD](https://gpuopen-librariesandsdks.github.io/adl/group__T__OVERRIDEAPI.html)
- [API de exibição do driver NVIDIA](https://docs.nvidia.com/nvapi/group__dispcontrol.html)
