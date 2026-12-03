using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Resources;

// Plugin identity. The Guid is the immutable plugin Identifier; never change it.
[assembly: Guid("97D3A484-F3F6-4A40-B26E-35A3141B5A89")]

// Manifest fields read by NINA.Plugin.PluginBase.
[assembly: AssemblyTitle("Astro-Messengers.io Alerts")]
[assembly: AssemblyDescription("Interrupts N.I.N.A. to observe the transients your Astro-Messengers.io alerts catch: GRBs, gravitational-wave counterparts, supernovae, neutrinos.")]
[assembly: AssemblyCompany("4Pi Technologies / Cédric Foellmi")]
[assembly: AssemblyProduct("AstroMessengers.NINA.Plugin")]
[assembly: AssemblyCopyright("Copyright © 2026 4Pi Technologies / Cédric Foellmi")]

// AssemblyVersion is read at runtime — bump on each release.
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]
[assembly: AssemblyInformationalVersion("0.1.0")]

[assembly: NeutralResourcesLanguage("en")]
[assembly: ComVisible(false)]
// GenerateAssemblyInfo is off, so the SDK does not emit this from the -windows TFM itself.
[assembly: SupportedOSPlatform("windows")]
[assembly: InternalsVisibleTo("AstroMessengers.NINA.Plugin.Tests")]

// PluginBase reads these AssemblyMetadata keys via reflection.
[assembly: AssemblyMetadata("License",                 "MPL-2.0")]
[assembly: AssemblyMetadata("LicenseURL",              "https://www.mozilla.org/en-US/MPL/2.0/")]
[assembly: AssemblyMetadata("Homepage",                "https://astro-messengers.io")]
[assembly: AssemblyMetadata("Repository",              "https://github.com/arcsecond-io/astro-messengers-nina-plugin")]
[assembly: AssemblyMetadata("ChangelogURL",            "https://github.com/arcsecond-io/astro-messengers-nina-plugin/releases")]
[assembly: AssemblyMetadata("Tags",                    "Astro-Messengers.io,Transients,Alerts,GRB,GCN,TNS,Target of Opportunity,Sequencer,Trigger")]
[assembly: AssemblyMetadata("MinimumApplicationVersion", "3.2.0.0")]
[assembly: AssemblyMetadata("LongDescription",         @"Turns N.I.N.A. into a target-of-opportunity rig for the transients Astro-Messengers.io (https://astro-messengers.io) follows: GCN (SVOM, Fermi, Einstein Probe, IceCube, LVK), TNS and the alert brokers. Works with NINA 3.2 and 3.3.

Sign in with your Astro-Messengers.io account (free; if you have an Arcsecond.io account already, it is the same one): this NINA registers itself as a rig. On astro-messengers.io, choose it as a destination of any of your alerts. Whenever an event passes that alert's filter, it is pushed to this NINA over a live connection, within seconds.

Put the ""Observe transient alerts"" trigger on your sequence. When an alert arrives and the event can be observed from your site - above your minimum altitude, with an error box small enough, recent enough - the trigger interrupts the sequence at the next instruction (or at once, aborting the current exposure, if you want), builds a target at the event's coordinates from one of your own target templates, runs it, then returns to the interrupted target and resumes guiding. The alert's history on astro-messengers.io shows what each rig did with each event.

Privacy: you sign in with your Astro-Messengers.io account; the password is never stored. The session token is stored encrypted with Windows DPAPI. The plugin sends nothing about your images, profile or settings: only the rig's name and versions, and what it did with each alert.")]
[assembly: AssemblyMetadata("FeaturedImageURL",        "https://raw.githubusercontent.com/arcsecond-io/astro-messengers-nina-plugin/main/assets/nina-plugin-featured.png")]
