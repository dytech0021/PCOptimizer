# Roteiro de testes: estabilidade do Dota 2 com o PC Optimizer 1.98

**Para quem é:** o Claude que controla o PC do usuário.
**PC:** i9-12900H (6 P-cores + 8 E-cores), RX 9070 XT, 32 GB, Windows build 26300, monitor 3440x1440.
**Jogo:** Dota 2 em DX11, janela sem borda.
**Objetivo:** medir a **estabilidade**, ou seja, frametime constante, 1% low e travadas, e não só o FPS médio. Os resultados decidem o que fica fixo no app. **Na dúvida, nada muda.**

Ponto de partida, conforme o relatório de 01/12:
- O perfil de CPU **Médio** deu cerca de +9 a 12% no FPS.
- O Turbo ficou dentro do ruído.
- Carga pesada ao fundo tirou cerca de 25% do FPS e 30% do 1% low.
- Ainda não há explicação para as quedas nas lutas reais (131,6 / 52,4 FPS).

---

## Regras para todas as medições

1. **Nada por cima do jogo.** Dispare o PresentMon por script ou atalho, sem a sua camada transparente na tela. Feche a janela flutuante de brilho do app com Ctrl+Shift+B.
   - Uma rodada com mais de 1% dos quadros fora de `Hardware: Independent Flip` ou `Hardware Composed: Independent Flip` é **inválida**. Repita.
2. **Rodadas de 60 s**, não de 14 a 20 s.
   - Use o PresentMon 2.6 no `dota2.exe`, com o conjunto **padrão** de colunas.
   - Não use `--v1_metrics`/`--v2_metrics`, para manter `MsCPUBusy`, `MsCPUWait`, `MsGPUBusy`, `MsGPUWait` e `PresentMode`.
3. **Aqueça e espere entre trocas.**
   - Faça 3 a 5 min na cena antes da 1ª rodada, e a mesma pausa entre rodadas.
   - Depois de trocar de modo, espere 10 a 20 s antes de gravar.
4. **Ordem ABBA BAAB…, em pares.**
   - Um par é formado por duas rodadas seguidas, e o lado que vai primeiro alterna de par em par.
   - Para ver uma diferença de 3%, são cerca de **10 pares**. Para 5%, cerca de **5 a 6 pares**.
   - **Nunca compare números de sessões diferentes.**
5. **HWiNFO em CSV** nos dois lados, com intervalo de pelo menos 2 s e os sensores de EC e SMBus desligados. Registre:
   - potência do pacote;
   - os limites "IA: Package-Level RAPL/PBM PL1/PL2", "Thermal" e "PROCHOT";
   - o clock efetivo dos P-cores e dos E-cores;
   - a temperatura.
6. **Métricas por rodada.** Frametime = `MsBetweenPresents`.
   - FPS médio, **1% low** e 0,1% low. Para o 0,1%, junte os quadros de todas as rodadas de cada lado.
   - Desvio padrão do frametime e **p99**.
   - **% de quadros acima de 10 ms** e acima de 16,7 ms.
   - Travadas por minuto: quadros acima de 2 vezes a mediana móvel de 30 quadros, ou acima de 33,3 ms.
   - % de quadros em cada **PresentMode**.
   - Nos quadros acima de 12 ms: medianas de `MsCPUBusy`, `MsGPUBusy` e `MsCPUWait`.
7. **Regra de decisão, definida antes de rodar.**
   - As métricas principais são 1% low, p99 e % acima de 10 ms.
   - É **"ganho"** quando a média das diferenças por par atinge o limiar do teste e o limite inferior do IC95 fica acima de 0.
   - É **"não pior"** quando o limite inferior do IC95 fica acima de −2%.
   - **Qualquer outro resultado é inconclusivo, e inconclusivo significa não mudar nada.**
8. **Troque o perfil de CPU só pelos botões do PC Optimizer.** Use o botão de nível, ou "Desativar" para voltar ao plano normal.
   - **Nunca** use `powercfg /delete`, `/duplicatescheme` ou `/setactive` próprios. Isso deixa o plano do app órfão.
   - Termine toda sessão com o **Médio** aplicado pelo botão.

Trecho de referência para as métricas. Adapte ao `constancia.py`; o que importa são as definições:

```python
import numpy as np, pandas as pd
def metricas(csv, proc='dota2'):
    d = pd.read_csv(csv); d = d[d.Application.str.lower().str.startswith(proc)]
    ft = d.MsBetweenPresents.to_numpy()[1:]; t = np.cumsum(ft) / 1000.0
    s = np.sort(ft)[::-1]; low = lambda p: 1000 / s[:max(1, int(len(s) * p))].mean()
    med = pd.Series(ft).rolling(30, center=True, min_periods=1).median().to_numpy()
    picos = t[(ft > 2 * med) | (ft > 33.3)]
    modos = d.PresentMode.value_counts(normalize=True)
    return dict(fps=1000/ft.mean(), low1=low(.01), low01=low(.001), sd_ms=ft.std(ddof=1),
                jitter_ms=np.abs(np.diff(ft)).mean(), p99_ms=np.percentile(ft, 99),
                pct_gt10=100*(ft > 10).mean(), pct_gt16_7=100*(ft > 16.667).mean(),
                travadas_min=len(picos)/(t[-1]/60),
                pct_direto=100*modos.filter(like='Independent Flip').sum(), n=len(ft)), picos
```

---

## Etapa 0: conferências rápidas, sem jogo (≈15 min)

Só leitura. Anote cada resultado.

| # | O que | Como | O que esperar / o que fazer |
|---|---|---|---|
| 0.1 | Versão do app | Selo de versão no PC Optimizer | **1.98.0 ou mais nova** |
| 0.2 | Perfil Médio ativo | `powercfg /getactivescheme` e `type "%LOCALAPPDATA%\PCOptimizer\cpu-tuning.json"` | Plano ativo `7d4c6f10-…`; no json, `OriginalScheme` = `8c5e7fda-…`. Se faltar o json ou o original for outro: feche o app (bandeja também), rode `powercfg /setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c`, abra o app e clique no botão de nível **Médio** |
| 0.3 | **Memória em canal duplo a 3200** | `Get-CimInstance Win32_PhysicalMemory \| Format-Table BankLabel,DeviceLocator,Capacity,Speed,ConfiguredClockSpeed`, mais o CPU-Z (aba Memory) | 2 módulos em canais diferentes, `ConfiguredClockSpeed` 3200, "Dual". Canal único custa de 8 a 20% no 1% low em jogo limitado pela CPU. Se for o caso, avisar o usuário (é troca de hardware) |
| 0.4 | **Como a RX 9070 XT está ligada** | GPU-Z, campo "Bus Interface", com o teste de renderização (botão "?") rodando; anotar também o "Resizable BAR" | x4 3.0 = Thunderbolt/USB4; x4 4.0 = OCuLink; x8/x16 4.0 = slot. Caixa externa derruba o 1% low em cena limitada pela CPU: avisar o usuário |
| 0.5 | Timers no boot | `bcdedit /enum '{current}'` (PowerShell como administrador) | Se aparecer `useplatformclock`, `useplatformtick`, `disabledynamictick`, `tscsyncpolicy` ou `numproc` menor que 20, **avisar o usuário** antes de remover (tenha a chave do BitLocker à mão) |
| 0.6 | Taxa do monitor e FreeSync | Configurações > Tela > Avançado; Adrenalin > Tela | Anotar a taxa real (Hz) e se o FreeSync está ligado. O limite de FPS ideal depende disso (etapa 6) |
| 0.7 | Cache de shaders | `Get-ChildItem $env:LOCALAPPDATA\AMD\DxCache \| Sort LastWriteTime \| Select -First 5 Name,LastWriteTime,Length` | Se os arquivos forem muito recentes, o cache foi apagado há pouco (as versões antigas do app faziam isso). Jogue 1 ou 2 partidas antes de medir |
| 0.8 | HAGS | Configurações > Sistema > Tela > Gráficos > Configurações padrão | Anotar ligado/desligado (etapa 7, opcional) |
| 0.9 | MPO | `reg query HKLM\SOFTWARE\Microsoft\Windows\Dwm /v OverlayTestMode` | Não deve existir. Se der 5, avisar o usuário (o valor desliga o MPO) |
| 0.10 | Power throttling | `reg query "HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling" /v PowerThrottlingOff` | Anotar o valor (etapa 5) |

---

## Etapa 1: baixar o replay da partida 9113817067 **hoje**

Replays ficam disponíveis por cerca de 2 semanas, até ~15/12. Esse replay tem a luta em que o FPS caiu para 131,6 / 52,4 e vira a bancada repetível das etapas seguintes.

---

## Etapa 2: partidas reais gravadas (a mais importante)

- **Configuração:** Médio ativo, Turbo desligado, uso normal de jogo (Discord etc. como o usuário costuma usar).
- **Captura:** PresentMon e HWiNFO do início ao fim, em **3 a 5 partidas inteiras**.
- **Por minuto:** 1% low, 0,1% low, p99, desvio, % acima de 10 e de 16,7 ms, travadas/min e PresentMode. Alinhe com os momentos de luta, as flags de PL e térmica do HWiNFO e o uso de CPU dos outros processos.
- **Para cada quadro acima de 12 ms, classifique:**
  - `MsCPUBusy` alto → limite de CPU (as etapas 3, 6 e 8 ajudam);
  - `MsGPUBusy` alto → GPU ou o link da placa (conferência 0.4);
  - os dois baixos, com `MsCPUWait` ou `DisplayLatency` altos → apresentação, sobreposição ou evento externo.
- **Uma vez, fora de ranqueada:** rode o LatencyMon por 10 min para descartar DPC de Wi-Fi ou ACPI.
- **Confira no log do app** (`%LOCALAPPDATA%\PCOptimizer\logs\`) a linha nova `Jogo na frente: dota2 (estado do shell N)`. Anote o **N**: é o que o Windows informa para o Dota sem borda.

## Etapa 3: replay como bancada

- **Trecho:** o replay da etapa 1, de 11:30 a 12:30, velocidade 1x, câmera fixa no mesmo herói.
- **Rodadas:** 4 repetições de 60 s, com o Médio ativo.
- **Como ler:**
  - pico sempre no mesmo instante do jogo = conteúdo (CPU da luta);
  - pico que some da 1ª para a 2ª repetição = shader **ou** carregamento de disco (registre as leituras de disco para separar);
  - pico em instantes aleatórios = causa externa.

## Etapa 4: o próprio app atrapalha?

Faça esta etapa só se o usuário usa barra transparente, luz noturna do app, brilho por software ou o modo de acesso remoto.

1. Com cada uma dessas funções ligada e depois desligada, faça uma rodada de 30 s olhando só o **PresentMode** do `dota2.exe`.
2. Depois compare, em ABBA, **A** = app fechado (o perfil continua valendo) com **B** = app na bandeja com as janelas fechadas. Use 3 a 5 min por modo.
3. Procure picos periódicos de 2 s, 3 s, 4 s, 15 s ou 60 s.

Conclusão possível: só "o custo fica abaixo de X", nunca "custo zero".

## Etapa 5: power throttling, conferência direta sem FPS

1. Rode uma carga de 2 threads.
2. No Gerenciador de Tarefas, ligue nela o **Modo de eficiência** e olhe o uso por processador lógico. Os E-cores são os lógicos **12 a 19**.
3. Repita com `PowerThrottlingOff=1` e sem o valor, reiniciando entre os dois.

Se a carga ficar nos E-cores nos dois casos, a chave não faz nada na tomada. Se ela for para os P-cores só com a chave, **avisar**: o item "Power throttling" do app deveria vir desmarcado em CPU híbrida.

## Etapa 6: limite de FPS

Faça esta etapa só se o FreeSync estiver confirmado (0.6) e o HWiNFO mostrar limite de potência ou térmico nas lutas (etapa 2).

- **Base:** com o FreeSync, `fps_max` cerca de 3% abaixo da taxa do monitor (175 Hz → 170).
- **Teste:** ABBA no replay, 170 contra 144, com 4 a 6 pares de 60 s.
- **Decisão:** pelo **p99 e pelas travadas/min nas lutas**, não pela média.

## Etapa 7 (opcional): HAGS ligado contra desligado

- Cada troca exige reiniciar: ordem A-B-A-B **por boot**, com pelo menos 2 boots por lado e 5 rodadas de 60 s por boot.
- Empate = deixar como está.

## Etapa 8 (opcional): opções gráficas que pesam na CPU, uma por vez

Faça esta etapa se a etapa 2 mostrar quadros lentos de CPU.

- **Ordem:** sombras um nível abaixo, água de alta qualidade desligada, criaturas de ambiente, retrato animado, simulação de tecido e compute shaders.
- **Rodadas:** pelo menos 5 pares de 60 s por opção.
- **Decisão:** só adotar se passar de cerca de 5% e aparecer em todos os pares.

## Etapa 9 (opcional): Médio contra normal em carga sustentada

Antes de começar, sem jogo, compare os dois planos:
`powercfg /qh 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c 54533251-82be-4824-96c1-47b60b740d00 > normal.txt`
Repita para `7d4c6f10-3f82-4ea9-a1c9-12900a1d0002` e rode `fc normal.txt medio.txt`.

- **Teste:** A = Médio (botão) contra B = normal ("Desativar"), 4 pares de **3 min**.
- **Responde a:** se os +12% se mantêm fora da janela curta de turbo (PL2) e se o Médio bate mais cedo no limite de potência.
- **O diff mostra a alavanca real do perfil.** Mudar o perfil no app exige o OK do usuário.

---

## O que devolver ao usuário

Um resumo com:
1. As conferências da etapa 0, uma linha cada.
2. Para cada etapa feita:
   - a tabela de pares (FPS, 1% low, p99, % acima de 10 ms, travadas/min, % Independent Flip);
   - a diferença média com IC95;
   - a decisão: **ganho**, **não pior** ou **inconclusivo**.
3. Na etapa 2: os minutos piores de cada partida, com a classificação CPU, GPU ou apresentação, e as flags do HWiNFO nesses minutos.
4. O valor **N** do "estado do shell" registrado no log do app.
5. Os CSVs brutos numa pasta, com nomes que digam o modo, o par e o horário.
