<script lang="ts">
  import { instance } from "../../stores/instance.svelte";
  import { router } from "../../router.svelte";
  import NotFoundState from "../ui/NotFoundState.svelte";

  // The project in the address is not one the viewer can access (TOBS-146): the API answers 404 for every read under
  // it, so say that once for the whole page instead of letting each surface render an empty, healthy-looking project.
  // Offers the first project the viewer does have, when there is one.
  interface Props {
    projectId: string;
  }
  let { projectId }: Props = $props();

  const other = $derived(instance.projects.find((p) => p.id !== projectId));
</script>

<NotFoundState
  title="Project not found"
  message={`There is no project ${projectId} on this instance, or it is not one you can access. Check the link, or pick a project from the switcher.`}
  href={other ? router.projectHref(other.id, "/issues") : undefined}
  linkLabel={other ? `Go to ${other.name}` : undefined}
/>
