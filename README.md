# JollyPLCSimulator

JollyPLCSimulator is a Windows-based programmable logic controller (PLC) development, programming and simulation environment written in C# using .NET 10 and WPF.

The application provides an integrated workspace for creating ladder logic, writing Structured Text function blocks, monitoring PLC variables and testing control sequences against virtual inputs, outputs and machinery without requiring physical PLC hardware.

## Features

### Graphical ladder editor

- Normally open and normally closed contacts.
- Standard, set and reset output coils.
- TON, TOF and TP timers and CTU and CTD counters.
- Series connections, parallel branches and nested parallel groups.
- Draggable branch junctions and horizontal instruction positioning with grid snapping.
- Editable operands, presets, rung titles and comments.
- Drag-and-drop editing, context menus, undo and redo.
- Zooming, scrolling and automatic canvas expansion.

### PLC runtime

- Configurable cyclic scan interval.
- Run, pause, stop, reset and single-scan execution.
- Additional cyclic tasks with configurable intervals and priorities.
- Symbolic Boolean and numeric variables.
- Virtual input and output channel mappings.
- In-memory retained values across warm resets.
- Independent function block instance state.

### Structured Text

Create reusable function blocks with declarations, initial values and input/output bindings. The supported language subset includes assignments, arithmetic, comparisons, Boolean expressions, IF/ELSIF/ELSE, FOR, WHILE and REPEAT statements. An execution budget protects the simulator against runaway loops. User-defined function authoring is available, although general function execution and nested calls are not yet supported.

### Typed memory and source interchange

- Variable and data type declaration inspection.
- Primitive types, structures, nested structures and multidimensional arrays.
- Symbolic member resolution and array bounds checking.
- Typed scalar memory access and parser diagnostics.
- Import and export of supported Structured Text and variable declarations.
- Read-only imported ladder and source browsing, with isolated offline execution of supported Boolean networks and restricted timer networks.

### Online monitoring and debugging

Inspect live variables, force supported Boolean and numeric values, release forces and monitor function block internals. Pause execution or advance one scan at a time. The timing trace displays up to 12 digital or numeric signals over the last 20 simulated seconds, subject to a 4,000-sample limit. Trace displays can be frozen, resumed or cleared.

### Virtual machinery designer

Create interactive simulation panels using switches, sensors, lamps and motor indicators. Map each device to a symbolic PLC variable, configure its label and drag it into position. Input devices control simulated values; output devices reflect the effective runtime state. Layouts are saved with the project.

### Development workspace

The native WPF interface includes a dark theme, compact graphical instruction toolbar, grouped menus, tabbed editors, searchable project explorer and resizable workspace panels. Project content is organised into variables, programs, function blocks, functions and configuration sections.

## Example projects

Eight editable examples are included. Double-click an example in Project Explorer to load it, saving any existing work first.

| Example | Demonstrates |
| --- | --- |
| Traffic Lights | Timed sequencing and interlocking of two traffic directions |
| Motor Start / Stop | Latching, stop control and overload simulation |
| Conveyor Belt | Motor control and jam detection |
| Water Tank | Level sensors and pump latching |
| Automatic Barrier | Vehicle detection and delayed closing |
| Car Park | Entry counting, capacity detection and reset |
| Bottle Filling | Timed filling and valve control |
| Automatic Doors | Presence detection and delayed closing |

Traffic Lights is the default startup project. Its editable ladder timers and Structured Text function block drive a UK-style red, red-and-amber, green and amber sequence, including all-red clearance intervals. Press Run to start the simulation. The ResetSequence input holds both directions red until released.

Other examples use manually operated virtual sensors and symbolic output indicators. The car park example counts entries up to five and supports reset; exits are not currently modelled.

## Getting started

### Requirements

- Windows with support for .NET 10 desktop applications.
- .NET 10 SDK.
- Visual Studio with the .NET desktop development workload, or the .NET CLI.
- x64 environment.

From the repository root:

```sh
dotnet build JollyPLCSimulator/JollyPLCSimulator.csproj -c Release
dotnet run --project JollyPLCSimulator/JollyPLCSimulator.csproj -c Release
```

### Typical workflow

1. Start the application and explore the default traffic light program.
2. Stop the PLC before making structural ladder changes.
3. Add rungs, contacts, branches, timers, counters or coils using the instruction toolbar.
4. Edit variable names and presets by double-clicking their labels.
5. Drag instruction symbols to adjust horizontal spacing; use Shift-drag to reorder supported instructions or move them between ordinary branch rows.
6. Drag blue junction handles to adjust branch connections.
7. Press Run and operate the virtual inputs.
8. Open Tools > Online watch / force or Timing trace to inspect execution.
9. Open Tools > Machinery designer to configure and operate virtual devices.
10. Save the project as a `.jplc` file.

## Local communications

An optional local TCP interface allows other applications to read simulated variables and write virtual inputs. Enable Local PLC link from the Tools menu. The listener is disabled by default and binds to `127.0.0.1:45000`.

Send one UTF-8 newline-terminated command per connection, for example:

```text
GET NorthRed
SET ResetSequence 1
SET ResetSequence 0
```

Responses use `OK`, `OK value` or `ERR message`. This is a custom local simulation protocol, not an industrial fieldbus implementation. Other local processes can access the listener while it is enabled.

## Project structure

| Project | Responsibility |
| --- | --- |
| JollyPLCSimulator | WPF application, graphical editors, monitoring and simulation panels |
| JollyPLCRuntime | PLC execution, instructions, Structured Text and typed memory |
| Tests | Runtime regression test harness |

Run the regression harness with:

```sh
dotnet run --project Tests/Tests.csproj
```

The supplied regression source covers core runtime behaviour, branch execution, Structured Text, variable forcing, typed memory and traffic light sequencing. Compilation, regression execution and interactive WPF testing of the current development snapshot still require verification.

## Current limitations

JollyPLCSimulator is under active development. It implements a subset of PLC programming and execution features rather than a complete IEC 61131-3 implementation. Ladder placement and nested junction routing remain constrained by the existing layout engine. Imported source execution supports only selected network shapes and instructions; unsupported networks are blocked. Full typed memory integration, general graphical function block wiring, persistent retention and comprehensive task lifecycle support remain outstanding. Timing is simulated rather than hard real-time, and machinery devices are symbolic rather than physical models.

## Future development

- Complete connectivity-based ladder editor with independent grid placement and automatic wire routing.
- Expanded standard function and function block library.
- Unified typed memory shared by ladder logic, Structured Text and future ANSI C execution.
- Advanced task scheduling, virtual hardware configuration and communications.
- Integrated graphical HMI designer with alarms, gauges, trends and operator screens.
- Animated virtual machinery and process simulation with automatic sensor feedback.
- Expanded regression testing and offline control-system validation.

## Intended use

JollyPLCSimulator is intended for software development, education, experimentation and offline PLC simulation. It is not a certified industrial controller or safety system and must not be used to control physical machinery or real traffic signals.
